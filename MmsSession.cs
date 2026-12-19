#if LIBIEC61850
using IEC61850.Client;
using IEC61850.Common;
using IEC61850.Server;
using System.Net;
using System.Net.Sockets;
#endif

namespace IEDMonitor;

public sealed record MmsReading(string Node, string Name, string Fc, float Number, uint Quality, DateTimeOffset Time)
{
    public string Value => Number.ToString("0.###");
    public string Reference { get; } = $"{Node}.{Name}";
    public string Timestamp => Time.UtcDateTime.ToString("dd.MM.yyyy HH:mm:ss.fff");
    public string Validity => (Quality & 3) switch {
        0 => "Хорошее", 1 => "Резерв", 2 => "Недостоверное", _ => "Сомнительное"
    };
    public string Color => (Quality & 3) switch { 0 => "#00736D", 3 => "#995400", _ => "#AD3030" };
    public string QualityCode => $"q = 0x{Quality:X4}";
    public string Caption => Name switch {
        "Hz" => "Частота, Гц", "TotW" => "Активная мощность, кВт",
        "TotVAr" => "Реактивная мощность, квар", "TotPF" => "Коэффициент мощности",
        "Ind1" => "Дискретный вход 1", "Ind2" => "Дискретный вход 2", "Loc" => "Местный режим", _ => Name
    };
}

internal sealed class MmsSession : IDisposable
{
    public int Port { get; private set; }
#if LIBIEC61850
    public static bool Available => true;
    private const string Address = "127.0.0.1";
    private readonly IedModel model = new("Demo");
    private IedServer? server;
    private IedConnection? client;
    private readonly List<(string Node, string Name, FunctionalConstraint Fc)> objects = [];
    private readonly List<Action<int, DateTime>> generators = [];
    private int cycle;

    public static MmsSession Connect()
    {
        var session = new MmsSession();
        try
        {
            session.StartSimulator();
            session.OpenClient();
            return session;
        }
        catch { session.Dispose(); throw; }
    }

    void StartSimulator()
    {
        var ld = new LogicalDevice("LD0",model);
        var common = new LogicalNode("LLN0",ld);
        var meter = new LogicalNode("MMXU1",ld);
        var inputs = new LogicalNode("GGIO1",ld);

        void Add(LogicalNode node, string name, Func<int,float> sample, bool status = false)
        {
            var obj = status ? CDC.Create_CDC_SPS(node,name,0) : CDC.Create_CDC_MV(node,name,0,false);
            DataAttribute Attribute(string field) => obj.GetChild(field) as DataAttribute
                ?? throw new InvalidDataException($"Нет атрибута {name}.{field}.");
            var value = Attribute(status ? "stVal" : "mag.f");
            var q = Attribute("q");
            var t = Attribute("t");
            generators.Add((i,now) => {
                if (status) server!.UpdateBooleanAttributeValue(value, sample(i) != 0);
                else server!.UpdateFloatAttributeValue(value, sample(i));
                // An intentionally questionable channel exercises the client's quality display.
                server.UpdateQuality(q, name == "Ind2" ? (ushort)3 : (ushort)0);
                server.UpdateUTCTimeAttributeValue(t, now);
            });
        }
        Add(common,"Loc", _ => 1,true);
        Add(meter,"Hz", i => 50f + 0.04f * MathF.Sin(i * 0.5f));
        Add(meter,"TotW", i => 342.6f + 8 * MathF.Sin(i * 0.3f));
        Add(meter,"TotVAr", i => 28.4f + 2 * MathF.Cos(i * 0.3f));
        Add(meter,"TotPF", i => 0.995f + 0.002f * MathF.Cos(i * 0.25f));
        Add(inputs,"Ind1", i => (i / 4) % 2,true);
        Add(inputs,"Ind2", _ => 0,true);

        using var config = new IedServerConfig {
            MaxMmsConnections = 1, FileServiceEnabled = false,
            DynamicDataSetServiceEnabled = false, LogServiceEnabled = false
        };
        server = new IedServer(model, config);
        using (var local = new TcpListener(IPAddress.Loopback,0))
        {
            local.Start();
            Port = ((IPEndPoint)local.LocalEndpoint).Port;
        }
        server.Start(Address,Port);
        if (!server.IsRunning()) throw new IOException("Локальный симулятор не запустился.");
    }

    void OpenClient()
    {
        client = new IedConnection { ConnectTimeout = 2000, RequestTimeout = 2000 };
        client.Connect(Address,Port);
        foreach (var device in client.GetServerDirectory())
        foreach (var ln in client.GetLogicalDeviceDirectory(device))
        {
            var node = $"{device}/{ln}";
            foreach (var name in client.GetLogicalNodeDirectory(node,ACSIClass.ACSI_CLASS_DATA_OBJECT))
            {
                var fields = client.GetDataDirectoryFC($"{node}.{name}");
                if (fields.Contains("mag[MX]")) objects.Add((node,name,FunctionalConstraint.MX));
                else if (fields.Contains("stVal[ST]")) objects.Add((node,name,FunctionalConstraint.ST));
            }
        }
        if (objects.Count == 0) throw new InvalidDataException("Симулятор не вернул объекты MX или ST.");
    }

    public MmsReading[] Read()
    {
        ObjectDisposedException.ThrowIf(server == null || client == null,this);
        server.LockDataModel();
        try
        {
            var now = DateTime.UtcNow;
            foreach (var generate in generators) generate(cycle,now);
            cycle++;
        }
        finally { server.UnlockDataModel(); }

        // Read data, quality and time together in one FC-specific MMS structure per object.
        var rows = new List<MmsReading>();
        foreach (var (node,name,fc) in objects)
        {
            using var sample = client.ReadValue($"{node}.{name}",fc);
            if (sample.GetType() != MmsType.MMS_STRUCTURE || sample.Size() != 3)
                throw new InvalidDataException($"Неожиданная структура {node}.{name}.");
            using var value = sample.GetElement(0);
            using var q = sample.GetElement(1);
            using var t = sample.GetElement(2);
            if (q.GetType() != MmsType.MMS_BIT_STRING || t.GetType() != MmsType.MMS_UTC_TIME)
                throw new InvalidDataException($"Нет качества или времени у {node}.{name}.");
            float reading;
            if (fc == FunctionalConstraint.MX)
            {
                using var number = value.GetElement(0);
                reading = number.ToFloat();
            }
            else reading = value.GetBoolean() ? 1 : 0;
            rows.Add(new(node,name,fc.ToString(),reading,q.BitStringToUInt32(),
                DateTimeOffset.FromUnixTimeMilliseconds(checked((long)t.GetUtcTimeInMs()))));
        }
        return rows.ToArray();
    }

    public void Dispose()
    {
        client?.Dispose();
        client = null;
        server?.Stop();
        server?.Dispose();
        server = null;
        model.Dispose();
    }
#else
    public static bool Available => false;
    public static MmsSession Connect() => throw new NotSupportedException("Соберите модуль MMS по инструкции в README.");
    public MmsReading[] Read() => throw new NotSupportedException();
    public void Dispose() { }
#endif
}

/* Use the upstream defaults without per-request console traces in the desktop app. */
#include "stack_config.h"
#undef DEBUG_IED_SERVER
#define DEBUG_IED_SERVER 0

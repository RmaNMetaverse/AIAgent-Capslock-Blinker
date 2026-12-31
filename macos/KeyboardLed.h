#include <stdbool.h>

bool capslock_led_set(bool on, bool use_system_override);
void capslock_led_restore(void);
void capslock_led_request_access(void);

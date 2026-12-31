#include "KeyboardLed.h"
#include <ApplicationServices/ApplicationServices.h>
#include <IOKit/hid/IOHIDDeviceKeys.h>
#include <IOKit/hid/IOHIDLib.h>
#include <IOKit/hid/IOHIDUsageTables.h>
#include <IOKit/hidsystem/IOHIDEventSystemClient.h>
#include <IOKit/hidsystem/IOHIDServiceClient.h>

extern IOHIDEventSystemClientRef IOHIDEventSystemClientCreateWithType(
    CFAllocatorRef, uint32_t, CFDictionaryRef) __attribute__((weak_import));

static IOHIDManagerRef manager;
static CFMutableSetRef controlled;
static IOHIDEventSystemClientRef system_client;
static bool override_active;

struct phase {
    bool on;
    bool available;
};

static bool built_in_keyboard(CFTypeRef flag)
{
    if (!flag) return false;
    if (CFGetTypeID(flag) == CFBooleanGetTypeID()) return CFBooleanGetValue(flag);
    int value = 0;
    return CFGetTypeID(flag) == CFNumberGetTypeID() && CFNumberGetValue(flag, kCFNumberIntType, &value) && value != 0;
}

static bool set_system_override(CFStringRef mode)
{
    CFArrayRef services = IOHIDEventSystemClientCopyServices(system_client);
    if (!services) return false;
    bool written = false;
    for (CFIndex index = 0; index < CFArrayGetCount(services); index++) {
        IOHIDServiceClientRef service = (IOHIDServiceClientRef)CFArrayGetValueAtIndex(services, index);
        if (!IOHIDServiceClientConformsTo(service, kHIDPage_GenericDesktop, kHIDUsage_GD_Keyboard)) continue;
        CFTypeRef flag = IOHIDServiceClientCopyProperty(service, CFSTR(kIOHIDBuiltInKey));
        if (built_in_keyboard(flag) && IOHIDServiceClientSetProperty(service, CFSTR("HIDCapsLockLED"), mode))
            written = true;
        if (flag) CFRelease(flag);
    }
    CFRelease(services);
    return written;
}

static bool write_led(IOHIDElementRef element, CFIndex level)
{
    IOHIDDeviceRef device = IOHIDElementGetDevice(element);
    IOHIDValueRef value = IOHIDValueCreateWithIntegerValue(kCFAllocatorDefault, element, 0, level);
    if (!value) return false;
    bool written = IOHIDDeviceSetValue(device, element, value) == kIOReturnSuccess;
    CFRelease(value);
    return written;
}

static void restore_element(const void *value, void *context)
{
    IOHIDElementRef element = (IOHIDElementRef)value;
    bool locked = *(const bool *)context;
    write_led(element, locked ? IOHIDElementGetLogicalMax(element) : 0);
}

static void set_device(const void *value, void *context)
{
    IOHIDDeviceRef device = (IOHIDDeviceRef)value;
    if (override_active && built_in_keyboard(IOHIDDeviceGetProperty(device, CFSTR(kIOHIDBuiltInKey)))) return;
    struct phase *phase = context;
    CFArrayRef elements = IOHIDDeviceCopyMatchingElements(device, NULL, kIOHIDOptionsTypeNone);
    if (!elements) return;
    for (CFIndex index = 0; index < CFArrayGetCount(elements); index++) {
        IOHIDElementRef element = (IOHIDElementRef)CFArrayGetValueAtIndex(elements, index);
        if (IOHIDElementGetType(element) != kIOHIDElementTypeOutput ||
            IOHIDElementGetUsagePage(element) != kHIDPage_LEDs ||
            IOHIDElementGetUsage(element) != kHIDUsage_LED_CapsLock) continue;
        CFIndex maximum = IOHIDElementGetLogicalMax(element);
        if (maximum > 0 && write_led(element, phase->on ? maximum : 0)) {
            CFSetAddValue(controlled, element);
            phase->available = true;
        }
    }
    CFRelease(elements);
}

bool capslock_led_set(bool on, bool use_system_override)
{
    bool override_written = false;
    if (use_system_override) {
        // Tahoe can acknowledge direct writes while leaving the built-in LED unchanged.
        // The optional passive IOKit client changes only that LED's operating mode.
        if (!system_client && IOHIDEventSystemClientCreateWithType)
            system_client = IOHIDEventSystemClientCreateWithType(kCFAllocatorDefault, 2, NULL);
        if (system_client) {
            override_written = set_system_override(on ? CFSTR("On") : CFSTR("Off"));
            if (override_written) override_active = true;
        }
    }
    if (!manager) {
        manager = IOHIDManagerCreate(kCFAllocatorDefault, kIOHIDOptionsTypeNone);
        if (!manager) return override_written;
        const void *keys[] = { CFSTR(kIOHIDDeviceUsagePageKey), CFSTR(kIOHIDDeviceUsageKey) };
        int page = kHIDPage_GenericDesktop;
        int usage = kHIDUsage_GD_Keyboard;
        CFNumberRef page_number = CFNumberCreate(NULL, kCFNumberIntType, &page);
        CFNumberRef usage_number = CFNumberCreate(NULL, kCFNumberIntType, &usage);
        const void *values[] = { page_number, usage_number };
        CFDictionaryRef match = CFDictionaryCreate(NULL, keys, values, 2, &kCFTypeDictionaryKeyCallBacks,
                                                   &kCFTypeDictionaryValueCallBacks);
        IOHIDManagerSetDeviceMatching(manager, match);
        CFRelease(match);
        CFRelease(usage_number);
        CFRelease(page_number);
        if (IOHIDManagerOpen(manager, kIOHIDOptionsTypeNone) != kIOReturnSuccess) {
            CFRelease(manager);
            manager = NULL;
            return override_written;
        }
        controlled = CFSetCreateMutable(NULL, 0, &kCFTypeSetCallBacks);
    }
    CFSetRef devices = IOHIDManagerCopyDevices(manager);
    if (!devices) return override_written;
    struct phase phase = { on, false };
    CFSetApplyFunction(devices, set_device, &phase);
    CFRelease(devices);
    return phase.available || override_written;
}

void capslock_led_restore(void)
{
    if (system_client) {
        if (override_active) set_system_override(CFSTR("Auto"));
        CFRelease(system_client);
        system_client = NULL;
        override_active = false;
    }
    if (!manager) return;
    bool locked = (CGEventSourceFlagsState(kCGEventSourceStateCombinedSessionState) & kCGEventFlagMaskAlphaShift) != 0;
    CFSetApplyFunction(controlled, restore_element, &locked);
    CFRelease(controlled);
    controlled = NULL;
    IOHIDManagerClose(manager, kIOHIDOptionsTypeNone);
    CFRelease(manager);
    manager = NULL;
}

void capslock_led_request_access(void)
{
    IOHIDRequestAccess(kIOHIDRequestTypeListenEvent);
}

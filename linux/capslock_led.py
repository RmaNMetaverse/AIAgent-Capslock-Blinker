import os
from pathlib import Path


class CapsLockLed:
    def __init__(self, directory=Path("/sys/class/leds")):
        self.directory = directory
        self.devices = {}

    @staticmethod
    def write(path, value):
        # Opening an existing sysfs attribute never creates a file if a keyboard disappears.
        with open(os.open(path, os.O_WRONLY | os.O_TRUNC), "w", encoding="ascii") as attribute:
            attribute.write(f"{value}\n")

    def set(self, on):
        for device in self.directory.glob("*:capslock"):
            path = device / "brightness"
            try:
                maximum = int((device / "max_brightness").read_text())
                if maximum <= 0:
                    continue
                current = int(path.read_text())
                before, last = self.devices.get(path, (current, current))
                if current != last:
                    before = current
                target = maximum if on else 0
                # Always attempt the first write so read-only devices are reported accurately.
                if target != current or path not in self.devices:
                    self.write(path, target)
                self.devices[path] = (before, target)
            except (OSError, ValueError):
                self.restore_device(path)
        for path in list(self.devices):
            if not path.exists():
                self.devices.pop(path)
        return bool(self.devices)

    def restore_device(self, path):
        device = self.devices.pop(path, None)
        if device is None:
            return
        before, last = device
        try:
            if int(path.read_text()) == last:
                self.write(path, before)
        except (OSError, ValueError):
            pass

    def restore(self):
        for path in list(self.devices):
            self.restore_device(path)

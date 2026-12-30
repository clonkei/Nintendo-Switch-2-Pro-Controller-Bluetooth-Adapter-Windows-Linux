from math import hypot

from localization import APPLICATION_NAME, text

from evdev import AbsInfo, UInput, ecodes as e
from evdev.uinput import UInputError


# Map buttons by physical position, as on Windows.
BUTTON_MAP = (
    (2, e.BTN_SOUTH), (3, e.BTN_EAST), (0, e.BTN_WEST), (1, e.BTN_NORTH),
    (22, e.BTN_TL), (6, e.BTN_TR), (8, e.BTN_START), (9, e.BTN_SELECT),
    (12, e.BTN_MODE), (11, e.BTN_THUMBL), (10, e.BTN_THUMBR),
)
KEY_MASK = sum(1 << bit for bit, _ in BUTTON_MAP)
MAPPED_BUTTONS = KEY_MASK | sum(1 << bit for bit in (7, 16, 17, 18, 19, 23))
STICKS = (e.ABS_X, e.ABS_Y, e.ABS_RX, e.ABS_RY)
TRIGGERS = (e.ABS_Z, e.ABS_RZ)
DPAD = (e.ABS_HAT0X, e.ABS_HAT0Y)
AXES = STICKS + TRIGGERS + DPAD
STICK_CENTER = 2048
STICK_DEAD_ZONE = 120
# Allow full movement before the stick reaches the limits of the raw range.
LEFT_STICK_FULL_TILT = 1750
LEFT_STICK_DOWN_FULL_TILT = 1450


def scale_left_stick(raw_x, raw_y):
    """Normalize the left stick with a circular dead zone that preserves direction."""
    x = raw_x - STICK_CENTER
    y = raw_y - STICK_CENTER
    radius = hypot(x, y)
    if radius <= STICK_DEAD_ZONE:
        return 0, 0

    # The measured physical range is shorter toward the bottom of the stick gate.
    downward = max(0, -y) / radius
    full_tilt = LEFT_STICK_FULL_TILT - downward * (LEFT_STICK_FULL_TILT - LEFT_STICK_DOWN_FULL_TILT)
    magnitude = min(radius, full_tilt) - STICK_DEAD_ZONE
    scale = magnitude * 32767 / ((full_tilt - STICK_DEAD_ZONE) * radius)
    return round(x * scale), round(y * scale)


def scale_axis(value):
    """Normalize one right-stick axis and suppress movement near its center."""
    offset = value - STICK_CENTER
    magnitude = max(0, abs(offset) - STICK_DEAD_ZONE)
    axis_range = (STICK_CENTER if offset < 0 else 4095 - STICK_CENTER) - STICK_DEAD_ZONE
    scaled = magnitude * 32767 // axis_range
    return -scaled if offset < 0 else scaled


def open_controller():
    """Create the Xbox 360-compatible device through Linux uinput."""
    capabilities = {
        e.EV_KEY: [code for _, code in BUTTON_MAP],
        e.EV_FF: [e.FF_RUMBLE],
        e.EV_ABS: [
            *((code, AbsInfo(0, -32767, 32767, 0, 0, 0)) for code in STICKS),
            *((code, AbsInfo(0, 0, 255, 0, 0, 0)) for code in TRIGGERS),
            *((code, AbsInfo(0, -1, 1, 0, 0, 0)) for code in DPAD),
        ],
    }
    try:
        # Xbox 360 identity and axes for SDL and Steam Input.
        return UInput(capabilities, name=f"{APPLICATION_NAME} Xbox 360", bustype=e.BUS_USB,
                      vendor=0x045E, product=0x028E, version=0x0114)
    except (OSError, UInputError) as error:
        raise OSError(text(f"Could not open /dev/uinput. Check permissions in README-en.md ({error}).",
                           f"No se pudo abrir /dev/uinput. Revisa los permisos en README-es.md ({error}).")) from error


class VirtualController:
    """Translate physical reports into Linux input events and send only changes."""
    def __init__(self, device):
        self.device = device
        self.buttons = 0
        self.axes = (0,) * len(AXES)

    def send(self, report):
        """Send button and axis updates as one event frame."""
        buttons, ix, iy, dx, dy = report
        left_x, left_y = scale_left_stick(ix, iy)
        # Linux stick Y axes are positive downward.
        axes = (
            left_x, -left_y, scale_axis(dx), -scale_axis(dy),
            255 if buttons & (1 << 23) else 0,
            255 if buttons & (1 << 7) else 0,
            ((buttons >> 18) & 1) - ((buttons >> 19) & 1),
            ((buttons >> 16) & 1) - ((buttons >> 17) & 1),
        )
        keys = buttons & KEY_MASK
        changed_keys = self.buttons ^ keys
        if changed_keys == 0 and axes == self.axes:
            return

        for bit, code in BUTTON_MAP:
            if changed_keys & (1 << bit):
                self.device.write(e.EV_KEY, code, (keys >> bit) & 1)
        for code, previous, value in zip(AXES, self.axes, axes):
            if previous != value:
                self.device.write(e.EV_ABS, code, value)
        self.device.syn()
        self.buttons = keys
        self.axes = axes

# Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux

[Leer en español](README-es.md)

Choose the instructions for [Windows 11](#windows-11) or [Linux](#linux).

Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux shows its version at startup. Run it with `--version` to check the version without connecting the controller. The `VERSION` file sets the version for both platforms.

After the Bluetooth connection is established, Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux requests a steady player 1 light.

On the first interactive launch, choose **1. Español** or **2. English**. Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux remembers your selection. Press **Ctrl+R** while the app console is active to clear your preferences and quit. The console will ask you to restart Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux to configure it again.

## Windows 11

Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux connects to a Nintendo Switch 2 Pro Controller with Bluetooth. During initial setup, choose **1. Xbox 360 (ViGEmBus)** or **2. Nintendo Switch Pro (Vibepollo)**. Windows remembers your choice. Use `--xbox` or `--nintendo` to override the saved mode for a single launch.

### 1. Install the driver for your chosen mode

- **Xbox 360.** Open the official release page. Under **Assets**, download **ViGEmBus_1.22.0_x64_x86_arm64.exe** and run the installer. Restart if prompted. [ViGEmBus 1.22.0](https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0)
- **Nintendo Switch Pro.** Follow the Vibepollo installation steps below.

#### Install the Vibepollo virtual gamepad driver

1. Download the Windows x64 MSI from a stable Vibepollo release. [Official download](https://github.com/Nonary/Vibepollo/releases/latest)
2. Run the MSI and keep the **virtual gamepad driver** option selected. Finish the installation and restart Windows if prompted. The driver is free to use without license activation. [Vibepollo installation notes](https://github.com/Nonary/Vibepollo/blob/master/release_notes/2.0.0.md)
3. Open **Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.exe**, choose **2. Nintendo Switch Pro (Vibepollo)** and connect the controller. Open **Steam → Settings → Controller** to check detection, buttons, sticks and vibration.

Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux talks directly to the installed driver. If it reports a missing driver or an incompatible profile, make sure the virtual gamepad component from a recent stable Vibepollo release is installed. Option **1. Xbox 360** uses ViGEmBus.

### 2. Set up Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux

You need Windows 11 x64 with Bluetooth enabled.

**From source.** Clone the repository or extract the source ZIP. Install the [.NET 10 SDK for x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and run this PowerShell command from the project root, where the `VERSION` file is located:

```powershell
dotnet publish "Code/Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.csproj" -c Release -r win-x64 --self-contained false -o Program
```

Once the build finishes, open **Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.exe** from **Program**. Keep the files in that folder together. Git ignores **Program**.

### 3. Connect the controller and test it in Steam

1. Close any previous instance of Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux and other apps using the controller. Disconnect the USB cable.
2. Open **Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux.exe** and select a mode. If you have already paired the controller with Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux, press **HOME**. If it does not connect, hold **SYNC** next to the USB-C port until the lights flash.
3. When the console says the controller is connected, open **Steam → Settings → Controller**. Find the profile you selected and use Steam's input test to check the buttons and sticks.
4. Enable Steam Input for the selected profile if your game needs it. Keep Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux open while playing. Press **Ctrl+C** to quit.

In Xbox 360 mode, the physical Nintendo **B** button at the bottom acts as Xbox **A**. Both modes forward buttons, the D-pad, sticks and digital triggers, and receive vibration commands from games.

Vibration on the physical controller has been confirmed in Steam with the Nintendo Switch Pro profile (Vibepollo) Xbox 360 profile.

### If Steam does not detect the controller

- Press **Windows+R**, enter `joy.cpl` and press **Enter**. If the virtual controller appears and responds there, reopen Steam and check **Settings → Controller** again.
- If Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux asks for ViGEmBus, install or update it as described in step 1 and restart the app.
- If the physical controller does not connect, check its battery, make sure Bluetooth is enabled and confirm that the lights flash when you hold **SYNC**. If you added it through Windows Bluetooth settings, remove it there and hold **SYNC** again with Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux open.

## Linux

**Status: Not tested.** Linux support is included. The Bluetooth connection, Steam detection and vibration still need testing with a physical controller on Linux.

You need Bluetooth LE, BlueZ 5.55 or newer running, Python 3.11 or newer and Steam. The **Linux** folder contains the implementation for an Xbox 360-style virtual controller with buttons, a D-pad, sticks, digital triggers and forwarding of game vibration commands.

### Set up the environment

From the project root, in a terminal in your graphical session, run:

```bash
python3 -m venv .venv
.venv/bin/python -m pip install -r Linux/requirements.txt
sudo install -m 0644 Linux/70-switch2-pro-bluetooth-adapter.rules /etc/udev/rules.d/70-switch2-pro-bluetooth-adapter.rules
sudo udevadm control --reload-rules
```

The rule grants the active graphical session access to the virtual controller. If your distribution packages `venv` separately, install that package before creating the environment. If `evdev` needs to build from source, install your distribution's build tools and the Python and Linux userspace API headers.

If `/dev/uinput` is missing, run `sudo modprobe uinput`. If your user still lacks write access to the device, run this command. It requires `setfacl` from the `acl` package.

```bash
sudo setfacl -m "u:$(id -un):rw" /dev/uinput
```

You may need to grant access again if the system recreates `/dev/uinput`, for example after a restart.

### Connect the controller and test it in Steam

1. Enable Bluetooth and disconnect the controller's USB cable. From the project root, run `.venv/bin/python Linux/switch2_pro_bluetooth_adapter.py` as your regular user.
2. The first time you use this Bluetooth adapter, hold **SYNC** until the lights flash. Press **HOME** on later connections. If your adapter is named `hci1`, add `--adapter hci1`.
3. When the console says the controller is connected, open **Steam → Settings → Controller** and test the Xbox 360 controller. Enable Steam Input for the game if needed.
4. Keep Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux open while playing. Press **Ctrl+C** to quit and remove the virtual controller.

On Bluetooth link loss, the adapter releases the controls and scans again while keeping the virtual Xbox 360 device available. Press **HOME** if the controller is asleep.

### Check Bluetooth latency

If LB/RB feels uneven in Steam, run `sudo btmon` while reconnecting and check the interval in **LE Connection Complete** and **LE Connection Update Complete** events. As an optional system setting, set `MinConnectionInterval=12`, `MaxConnectionInterval=12` and `ConnectionLatency=0` under `[LE]` in `/etc/bluetooth/main.conf`. This requests a 15 ms interval through the BlueZ defaults. Save your previous values first, then restart Bluetooth and reconnect the controller. The setting affects other new BLE links, and per-device parameters can override these defaults. [BlueZ configuration reference](https://github.com/bluez/bluez/blob/master/src/main.conf)

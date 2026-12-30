# Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux

[Leer en español](README-es.md)

Choose the instructions for [Windows 11](#windows-11) or [Linux](#linux).

Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux shows its version at startup. Run it with `--version` to check the version without connecting the controller. The `VERSION` file sets the version for both platforms.

After the Bluetooth connection is established, Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux requests a steady player 1 light.

On the first interactive launch , choose **1. Español** or **2. English**. Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux remembers your selection. Press **Ctrl+R** while the app console is active to clear your preferences and quit. The console will ask you to restart Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux to configure it again.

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

**Verified on Bazzite.** Steam received button and stick input from the virtual Xbox 360 controller, and the physical controller vibrated with the BlueZ patch and the evdev effect handling in this version.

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

### Set up BlueZ on Bazzite

The controller was tested on Bazzite stable 45.20261228 x86-64 with an Intel AX211 adapter and the image's bundled `terra-bluez 5.87+1.git8750129efca8-2.fc45`. The LE link opened, but GATT discovery stalled waiting for a response to the secondary-service query. The patch skips that query only for the Switch 2 Pro and continues discovering the characteristics required for input and vibration. It adapts Martin BTS's [BlueZ patch proposal](https://lore-kernel.gnuweeb.org/linux-bluetooth/20260403085555.23871-2-martinbts@gmx.net/T/).

If you use that Bazzite build, verify the package with `rpm -qf /usr/libexec/bluetooth/bluetoothd`. From the project root, build the binary using Podman, `curl`, `rpm2cpio` and `cpio`. The container keeps the Terra patches and adds the controller fix. Run the commands in order and continue after each step succeeds.

```bash
work=$(mktemp -d)
curl -fL 'https://repos.fyralabs.com/terra45-extras-source/terra-bluez-0%3A5.87%2B1.git8750129efca8-2.fc45.src.rpm' -o "$work/terra-bluez.src.rpm"
mkdir -p "$work/rpmbuild/SOURCES" "$work/rpmbuild/SPECS"
rpm2cpio "$work/terra-bluez.src.rpm" |
    (cd "$work/rpmbuild/SOURCES" && cpio -id --quiet)
cp Linux/bluez-bazzite/*.patch "$work/rpmbuild/SOURCES/"
cp Linux/bluez-bazzite/terra-bluez.spec "$work/rpmbuild/SPECS/"
podman run --rm -v "$work:/work:Z" registry.fedoraproject.org/fedora:45 bash -ec '
    spec=/work/rpmbuild/SPECS/terra-bluez.spec
    dnf -y install rpm-build dnf5-plugins gcc
    dnf -y builddep "$spec"
    rpmbuild -bb --define "_topdir /work/rpmbuild" "$spec"
'
mkdir "$work/extracted"
rpm2cpio "$work"/rpmbuild/RPMS/x86_64/terra-bluez-5*.rpm |
    (cd "$work/extracted" && cpio -id --quiet './usr/libexec/bluetooth/bluetoothd')
install -m 0755 "$work/extracted/usr/libexec/bluetooth/bluetoothd" Linux/bluez-bazzite/bluetoothd-switch2-v2
```

Install the binary once. The script configures the existing Bluetooth service to load it at boot and preserves SELinux labeling. Reboot after installation.

```bash
sudo bash Linux/bluez-bazzite/bluez-switch2-arranque.sh instalar
```

To return to the image's BlueZ, run the same command with `quitar` and reboot. To check which binary Bazzite loads after boot, run `systemctl show bluetooth -p ExecStart`. With the patch active it should show `/usr/local/libexec/bluetoothd-switch2`.

### Create a desktop shortcut

On KDE, run this from the project root after creating `.venv`. The shortcut opens the app in a terminal. If you move the project, recreate the shortcut from its new location.

```bash
desktop=$(xdg-user-dir DESKTOP)
launcher="$desktop/Switch 2 Pro Bluetooth Adapter.desktop"
cat > "$launcher" <<EOF
[Desktop Entry]
Type=Application
Name=Switch 2 Pro Bluetooth Adapter
Exec="$PWD/.venv/bin/python" "$PWD/Linux/switch2_pro_bluetooth_adapter.py"
Path=$PWD
Icon=input-gaming
Terminal=true
EOF
chmod +x "$launcher"
```

### Connect the controller and test it in Steam

1. Enable Bluetooth and disconnect the controller's USB cable. Open the desktop shortcut, or run `.venv/bin/python Linux/switch2_pro_bluetooth_adapter.py` from the project root as your regular user.
2. The first time you use this Bluetooth adapter, hold **SYNC** until the lights flash. Press **HOME** on later connections. If your adapter is named `hci1`, add `--adapter hci1`.
3. When the console says the controller is connected, open **Steam → Settings → Controller** and test the Xbox 360 controller's buttons, sticks and vibration. The physical B button maps to A in Steam. Enable Steam Input for the game if needed.
4. Keep Nintendo Switch 2 Pro Controller Bluetooth Adapter Windows-Linux open while playing. Press **Ctrl+C** to quit and remove the virtual controller.

On Bluetooth link loss, the adapter releases the controls and scans again while keeping the virtual Xbox 360 device available. Press **HOME** if the controller is asleep.

using System.IO;

namespace KerisStudio;

/// <summary>Talks to the mouse. Writes use the commands captured from Armoury Crate;
/// debounce and profile switching follow G-Helper (GPL-3.0, github.com/seerge/g-helper).</summary>
public record Reading(List<(string, string[])> Sections, int[] Values, int Profile);

public static class Mouse
{
    private static (KerisHid Dev, bool Omni, int Pid) Open()
    {
        var all = KerisHid.Enumerate(0x0B05).Where(d => d.UsagePage == 0xFF01).ToList();
        var info = all.FirstOrDefault(d => d.Pid == 0x1A66) ?? all.FirstOrDefault(d => d.Pid == 0x1ACE)
            ?? all.FirstOrDefault(d => d.Pid == 0x1A68) // 2.4 GHz dongle, untested
            ?? throw new IOException("No mouse or receiver found. Check the cable or dongle.");
        return (KerisHid.Open(info), info.Pid == 0x1ACE, info.Pid);
    }

    private static byte[] Exchange(KerisHid dev, bool omni, params byte[] command)
    {
        var request = new byte[dev.OutLen];
        request[0] = (byte)(omni ? 3 : 0); // report ID
        command.CopyTo(request, 1);
        var reply = dev.Transfer(request, 500).Skip(1).ToArray();
        if (reply.Length < 20 || reply[0] != command[0] || reply[1] != command[1])
            throw new IOException("Unexpected reply. Move the mouse to wake it, close Armoury Crate and retry.");
        return reply;
    }

    // indexes into a settings array
    public const int Idle = 0, Alert = 1, LiftOff = 2, Polling = 3, Snapping = 4, Tuning = 5,
        LedMode = 6, Brightness = 7, LedColor = 8, Dpi = 9, DpiColor = 13, Debounce = 17;

    private static int[] Values(KerisHid dev, bool omni)
    {
        byte[] Get(byte command, byte param = 0) => Exchange(dev, omni, 0x12, command, param);
        static int Rgb(byte[] b, int o) => b[o] << 16 | b[o + 1] << 8 | b[o + 2];
        var settings = Get(0x04);
        var dpi = Get(0x04, 2);
        var colors = Get(0x04, 3);
        var led = Get(0x03);
        var calibration = Get(0x06);
        var power = Get(0x07);
        var v = new int[18];
        v[Debounce] = settings[14];
        v[Idle] = power[5]; v[Alert] = power[6]; v[LiftOff] = calibration[7];
        v[Polling] = settings[12] & 7; v[Snapping] = settings[16];
        v[Tuning] = (short)(settings[18] | settings[19] << 8);
        v[LedMode] = led[4]; v[Brightness] = led[5]; v[LedColor] = Rgb(led, 6);
        for (var i = 0; i < 4; i++)
        {
            v[Dpi + i] = (dpi[4 + 4 * i] | dpi[5 + 4 * i] << 8) * 50 + 50;
            v[DpiColor + i] = Rgb(colors, 4 + 3 * i);
        }
        return v;
    }

    /// <summary>Sends only what differs between wanted and shown, then reads back. Does not save.</summary>
    public static void Apply(int[] wanted, int[] shown)
    {
        var changed = Enumerable.Range(0, wanted.Length).Where(i => wanted[i] != shown[i]).ToArray();
        if (changed.Length == 0) throw new IOException("Nothing to apply.");
        var (dev, omni, _) = Open();
        using var device = dev;

        var target = Values(dev, omni);
        foreach (var i in changed) target[i] = wanted[i];
        bool Has(params int[] ids) => ids.Any(changed.Contains);
        void Send(params byte[] command) => Exchange(dev, omni, command);
        static byte Byte(int value) => checked((byte)value);

        // Check everything before the first write.
        if (Has(Idle, Alert) && (target[Idle] is not ((>= 0 and <= 4) or 255) || target[Alert] is not (0 or 10 or 20 or 30)))
            throw new IOException("Unknown sleep or alert value. Nothing was sent.");
        if (Has(Tuning) && target[Tuning] is < -20 or > 20)
            throw new IOException("Angle tuning must be -20 to 20.");
        if (Has(LedMode, Brightness, LedColor) && (target[LedMode] is not (0 or 1 or 2 or 4 or 6) || target[Brightness] is < 0 or > 100))
            throw new IOException("Pick a lighting mode, with brightness 0 to 100.");
        if (Has(Debounce) && target[Debounce] is < 2 or > 7)
            throw new IOException("Debounce must be 12 to 32 ms.");
        for (var i = 0; i < 4; i++)
            if (Has(Dpi + i, DpiColor + i) && (target[Dpi + i] is < 100 or > 36000 || target[Dpi + i] % 50 != 0))
                throw new IOException("DPI must be 100 to 36000 in steps of 50.");

        if (Has(Idle, Alert)) Send(0x51, 0x37, 0, 0, Byte(target[Idle]), 0, Byte(target[Alert]));
        if (Has(LiftOff)) Send(0x51, 0x35, 0xFF, 0, 0xFF, Byte(target[LiftOff]));
        if (Has(Polling)) Send(0x51, 0x31, 4, 0, Byte(target[Polling]));
        if (Has(Debounce)) Send(0x51, 0x31, 5, 0, Byte(target[Debounce]));
        if (Has(Snapping)) Send(0x51, 0x31, 6, 0, Byte(target[Snapping]));
        if (Has(Tuning)) Send(0x51, 0x31, 0x0B, 0, (byte)(target[Tuning] & 0xFF), (byte)((target[Tuning] >> 8) & 0xFF));
        if (Has(LedMode, Brightness, LedColor))
        {
            var c = target[LedColor];
            Send(0x51, 0x28, 3, 0, Byte(target[LedMode]), Byte(target[Brightness]), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        }
        for (var i = 0; i < 4; i++)
        {
            if (!Has(Dpi + i, DpiColor + i)) continue;
            int raw = (target[Dpi + i] - 50) / 50, c = target[DpiColor + i];
            Send(0x51, 0x31, (byte)i, 0, (byte)raw, (byte)(raw >> 8), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        }

        var after = Values(dev, omni);
        if (changed.Any(i => after[i] != target[i]))
            throw new IOException("The mouse did not take every change. The list shows what it has now.");
    }

    /// <summary>Stores the current settings in the mouse.</summary>
    public static void Save()
    {
        var (dev, omni, _) = Open();
        using var device = dev;
        Exchange(dev, omni, 0x50, 0x03);
    }

    /// <summary>Makes another onboard profile (0 to 4) active. Does not save.</summary>
    public static void SwitchProfile(int profile)
    {
        if (profile is < 0 or > 4) throw new IOException("Profile must be 1 to 5.");
        var (dev, omni, _) = Open();
        using var device = dev;
        Exchange(dev, omni, 0x50, 0x02, (byte)profile);
        if (Exchange(dev, omni, 0x12, 0x00)[10] != profile)
            throw new IOException("The mouse did not switch profile.");
    }

    public static Reading ReadAll()
    {
        var (dev, omni, pid) = Open();
        using var device = dev;
        byte[] Get(byte command, byte param = 0) => Exchange(dev, omni, 0x12, command, param);

        var profile = Get(0x00);
        var settings = Get(0x04);
        var dpi = Get(0x04, 2);
        var colors = Get(0x04, 3);
        var led = Get(0x03);
        var buttons = Get(0x05);
        var calibration = Get(0x06);
        var power = Get(0x07);

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);
        static string Pick(string[] names, int i) => i < names.Length ? names[i] : $"unknown (0x{i:X2})";

        var firmware = omni ? 14 : 4;
        var idle = power[5] == 0xFF ? "never" : Pick(["1 minute", "2 minutes", "3 minutes", "5 minutes", "10 minutes"], power[5]);
        var alert = power[6] switch { 0 => "never", 10 => "20%", 20 => "25%", 30 => "50%", var v => $"unknown (0x{v:X2})" };

        var stages = Enumerable.Range(0, 4).Select(i =>
        {
            int x = U16(dpi, 4 + 4 * i) * 50 + 50, y = U16(dpi, 6 + 4 * i) * 50 + 50;
            var color = Convert.ToHexString(colors, 4 + 3 * i, 3);
            var active = profile[11] == i + 1 ? "  (active)" : "";
            return $"Stage {i + 1}: {(x == y ? $"{x}" : $"{x} x {y}")} DPI, color #{color}{active}";
        }).ToArray();

        string[] slots = ["Left", "Right", "Scroll click", "Backward", "Forward", "DPI", "Scroll up", "Scroll down"];
        var assigned = slots.Select((slot, i) =>
        {
            byte code = buttons[4 + 2 * i], type = buttons[5 + 2 * i];
            return $"{slot}: {Describe(code, type)}";
        }).ToArray();

        List<(string, string[])> sections =
        [
            ("Device", [omni ? "Connected through the Omni Receiver" : pid == 0x1A68 ? "Connected through the 2.4 GHz dongle" : "Connected by USB cable",
                pid == 0x1A68 ? "Mouse firmware: not read on this dongle"
                    : $"Mouse firmware {profile[firmware + 2]}.{profile[firmware + 1]}.{profile[firmware]}",
                $"Profile {profile[10] + 1}"]),
            ("Power", [$"Battery {power[4]}%{(power[9] != 0 ? ", charging" : "")}",
                $"Sleep after: {idle}", $"Low battery alert: {alert}"]),
            ("DPI", stages),
            ("Performance", [$"Polling rate: {Pick(["125", "250", "500", "1000"], settings[12] & 7)} Hz",
                $"Debounce: {Pick(["4", "8", "12", "16", "20", "24", "28", "32"], settings[14])} ms",
                $"Angle snapping: {(settings[16] != 0 ? "on" : "off")}",
                $"Angle tuning: {(short)U16(settings, 18)}",
                $"Lift-off distance: {Pick(["low", "high"], calibration[7])}"]),
            ("Lighting", [led[4] == 0xF0 ? "Off" : Pick(["Static", "Breathing", "Color cycle", "Mode 3", "Reactive", "Mode 5", "Battery"], led[4]),
                $"Brightness {led[5]}%, color #{Convert.ToHexString(led, 6, 3)}"]),
            ("Buttons", assigned),
        ];
        return new Reading(sections, Values(dev, omni), profile[10]);
    }

    private static string Describe(byte code, byte type)
    {
        if (code == 0xFF) return "disabled or key combo";
        if (type == 0)
            return code switch
            {
                >= 0x04 and <= 0x1D => $"Key {(char)('A' + code - 4)}",
                0x28 => "Key Enter",
                0xE0 => "Key L-Ctrl",
                _ => $"Key 0x{code:X2}",
            };
        return code switch
        {
            0xF0 => "Left click", 0xF1 => "Right click", 0xF2 => "Middle click", 0xE4 => "Backward",
            0xE5 => "Forward", 0xE6 => "DPI switch", 0xE8 => "Scroll up", 0xE9 => "Scroll down",
            _ => $"Function 0x{code:X2}",
        };
    }
}

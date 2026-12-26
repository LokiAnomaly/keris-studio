using System.IO;

namespace KerisStudio;

/// <summary>Talks to the mouse. Writes: power settings and save, as captured from Armoury Crate.</summary>
public record Reading(List<(string, string[])> Sections, byte Idle, byte Alert);

public static class Mouse
{
    private static (KerisHid Dev, bool Omni) Open()
    {
        var all = KerisHid.Enumerate(0x0B05).Where(d => d.UsagePage == 0xFF01).ToList();
        var info = all.FirstOrDefault(d => d.Pid == 0x1A66) ?? all.FirstOrDefault(d => d.Pid == 0x1ACE)
            ?? throw new IOException("No mouse or Omni Receiver found. Check the cable or dongle.");
        return (KerisHid.Open(info), info.Pid == 0x1ACE);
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

    /// <summary>Changes the sleep timer or the battery alert. Both travel in one command,
    /// so the other one is read first and sent back unchanged. Does not save.</summary>
    public static void SetPower(byte? newIdle, byte? newAlert)
    {
        var (dev, omni) = Open();
        using var _ = dev;
        if (omni) throw new IOException("Changes need the USB cable for now.");
        var now = Exchange(dev, omni, 0x12, 0x07);
        byte idle = newIdle ?? now[5], alert = newAlert ?? now[6];
        if (!(idle <= 4 || idle == 0xFF) || alert is not (0 or 10 or 20 or 30))
            throw new IOException("The mouse reports a value this app does not know. Nothing was sent.");
        Exchange(dev, omni, 0x51, 0x37, 0, 0, idle, 0, alert);
        var after = Exchange(dev, omni, 0x12, 0x07);
        if (after[5] != idle || after[6] != alert)
            throw new IOException("The mouse did not take the change. Refresh to see its current values.");
    }

    /// <summary>Stores the current settings in the mouse.</summary>
    public static void Save()
    {
        var (dev, omni) = Open();
        using var _ = dev;
        if (omni) throw new IOException("Saving needs the USB cable for now.");
        Exchange(dev, omni, 0x50, 0x03);
    }

    public static Reading ReadAll()
    {
        var (dev, omni) = Open();
        using var _ = dev;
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
            ("Device", [omni ? "Connected through the Omni Receiver" : "Connected by USB cable",
                $"Mouse firmware {profile[firmware + 2]}.{profile[firmware + 1]}.{profile[firmware]}",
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
        return new Reading(sections, power[5], power[6]);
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

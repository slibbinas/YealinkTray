// Presets: output and microphone pairs to switch between. Stored in settings.ini next to the exe.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace YealinkTray
{
    sealed class Preset
    {
        public string Name = "";
        public string RenderId = "";   // empty - leave the output unchanged
        public string CaptureId = "";  // empty - leave the microphone unchanged
        public string RenderName = ""; // device names, to find a device again when Windows gives it a new ID
        public string CaptureName = "";
        public bool Cycle = true;      // part of the double-click cycle
        public Glyph Icon = Glyph.Speaker;
        public string Color = "Blue";  // a name from Icons.Palette

        // A preset is active when every device it names is the current default.
        public bool Matches(AudioDevice render, AudioDevice capture)
        {
            if (RenderId == "" && CaptureId == "") return false;
            if (RenderId != "" && (render == null || render.Id != RenderId)) return false;
            if (CaptureId != "" && (capture == null || capture.Id != CaptureId)) return false;
            return true;
        }

        // Windows updates and driver reinstalls can give the same device a new ID. Points the preset to the
        // device that now has the saved name; returns true when something changed.
        public bool Relink(List<AudioDevice> renders, List<AudioDevice> captures)
        {
            bool render = Relink(renders, ref RenderId, ref RenderName);
            bool capture = Relink(captures, ref CaptureId, ref CaptureName);
            return render || capture;
        }

        static bool Relink(List<AudioDevice> devices, ref string id, ref string name)
        {
            if (id == "") return false;
            string savedId = id, savedName = name;
            var device = devices.Find(d => d.Id == savedId);
            if (device == null)
            {
                // Two devices with the same name: keep the preset as it is instead of guessing.
                var same = devices.FindAll(d => d.Active && PlainName(d.Name) == PlainName(savedName));
                if (same.Count != 1) return false;
                device = same[0];
            }
            id = device.Id;
            name = device.Name;
            return id != savedId || name != savedName;
        }

        // Windows numbers repeated adapters: "Monitor (3- HD Audio Driver)". The number can change.
        static string PlainName(string name)
        {
            return Regex.Replace(name, @"\(\d+- ", "(");
        }
    }

    static class PresetStore
    {
        const string Prefix = "preset=";
        const string SoundCheckPrefix = "soundcheck=";
        static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");

        // Beep and listen to the microphone after a switch.
        public static bool SoundCheck = true;

        public static List<Preset> Load()
        {
            var list = new List<Preset>();
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                if (line.StartsWith(SoundCheckPrefix)) SoundCheck = line != SoundCheckPrefix + "0";
                if (!line.StartsWith(Prefix)) continue;
                var f = line.Substring(Prefix.Length).Split('\t');
                Glyph icon;
                // Version 1.0.1 and older saved 6 fields, without the device names.
                if ((f.Length != 6 && f.Length != 8) || !Enum.TryParse(f[4], out icon)) continue;
                var p = new Preset { Name = f[0], RenderId = f[1], CaptureId = f[2], Cycle = f[3] == "1", Icon = icon, Color = f[5] };
                if (f.Length == 8)
                {
                    p.RenderName = f[6];
                    p.CaptureName = f[7];
                }
                list.Add(p);
            }
            return list;
        }

        public static void Save(List<Preset> presets)
        {
            var lines = new List<string> { SoundCheckPrefix + (SoundCheck ? "1" : "0") };
            foreach (var p in presets)
                lines.Add(Prefix + Clean(p.Name) + "\t" + p.RenderId + "\t" + p.CaptureId + "\t" + (p.Cycle ? "1" : "0") + "\t" + p.Icon + "\t" + p.Color
                    + "\t" + Clean(p.RenderName) + "\t" + Clean(p.CaptureName));
            File.WriteAllLines(FilePath, lines);
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}

// Presets: output and microphone pairs to switch between. Stored in settings.ini next to the exe.
using System;
using System.Collections.Generic;
using System.IO;

namespace YealinkTray
{
    sealed class Preset
    {
        public string Name = "";
        public string RenderId = "";   // empty - leave the output unchanged
        public string CaptureId = "";  // empty - leave the microphone unchanged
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
    }

    static class PresetStore
    {
        const string Prefix = "preset=";
        static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");

        public static List<Preset> Load()
        {
            var list = new List<Preset>();
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                if (!line.StartsWith(Prefix)) continue;
                var f = line.Substring(Prefix.Length).Split('\t');
                Glyph icon;
                if (f.Length != 6 || !Enum.TryParse(f[4], out icon)) continue;
                list.Add(new Preset { Name = f[0], RenderId = f[1], CaptureId = f[2], Cycle = f[3] == "1", Icon = icon, Color = f[5] });
            }
            return list;
        }

        public static void Save(List<Preset> presets)
        {
            var lines = new List<string>();
            foreach (var p in presets)
                lines.Add(Prefix + Clean(p.Name) + "\t" + p.RenderId + "\t" + p.CaptureId + "\t" + (p.Cycle ? "1" : "0") + "\t" + p.Icon + "\t" + p.Color);
            File.WriteAllLines(FilePath, lines);
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}

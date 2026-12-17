// Rinkiniai: garsiakalbio ir mikrofono poros, tarp kurių perjungiama. Saugomi bin\settings.ini.
using System;
using System.Collections.Generic;
using System.IO;

namespace YealinkTray
{
    sealed class Preset
    {
        public string Name = "";
        public string RenderId = "";   // tuščias - garsiakalbio nekeisti
        public string CaptureId = "";  // tuščias - mikrofono nekeisti
        public bool Cycle = true;      // dalyvauja dvigubo paspaudimo cikle

        // Rinkinys aktyvus, kai visi jo nurodyti įrenginiai yra numatytieji.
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
        const string Prefix = "rinkinys=";
        static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.ini");

        public static List<Preset> Load()
        {
            var list = new List<Preset>();
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                if (!line.StartsWith(Prefix)) continue;
                var f = line.Substring(Prefix.Length).Split('\t');
                if (f.Length != 4) continue;
                list.Add(new Preset { Name = f[0], RenderId = f[1], CaptureId = f[2], Cycle = f[3] == "1" });
            }
            return list;
        }

        public static void Save(List<Preset> presets)
        {
            var lines = new List<string>();
            foreach (var p in presets)
                lines.Add(Prefix + Clean(p.Name) + "\t" + p.RenderId + "\t" + p.CaptureId + "\t" + (p.Cycle ? "1" : "0"));
            File.WriteAllLines(FilePath, lines);
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }
    }
}

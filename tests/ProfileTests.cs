using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TuyaMCUAnalyzer;

class ProfileTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    // Independent expectations for every mapped observation in Captures.tsv.
    static string Expected(string key, Point p)
    {
        int n = p.Number;
        switch (key + "/" + p.Id)
        {
            case "AT4PBW/16": case "Neo-NAS-DM01W/1": return "Power state=" + n;
            case "AT4PBW/17":
                string s = "DP17 records";
                byte[] b = p.Data;
                Check(b.Length == 16, s);
                for (int i = 0; i < 16; i += 4)
                    s += " [ code=" + b[i] + " byte1=" + b[i+1] + " raw=" + (256*b[i+2]+b[i+3]) + "]";
                return s;
            case "DS06-Contact/1": return "Contact state=" + n;
            case "DS06-Contact/3": return "Battery code=" + n;
            case "Hiking-DTS238-7-60A/1": return "Switch state=" + n;
            case "Hiking-DTS238-7-60A/9": return "Countdown value=" + n;
            case "Neo-NAS-DM01W/2": return "Brightness value=" + (n/10m) + " %";
            case "PJ-MGW1103/18": return "Current value=" + (n/1000m) + " A";
            case "PJ-MGW1103/19": return "Active power value=" + (n/10m) + " W";
            case "PJ-MGW1103/20": return "Voltage value=" + (n/10m) + " V";
            case "Radar-MD5G20/1": return "Presence code=" + n;
            case "Radar-MD5G20/2": return "Sensitivity value=" + n;
            case "Radar-MD5G20/3": return "Near threshold value=" + n;
            case "Radar-MD5G20/4": return "Far threshold value=" + n;
            case "Radar-MD5G20/6": return "Self test code=" + n;
            case "Radar-MD5G20/9": return "Target distance value=" + n;
            case "Radar-MD5G20/101": return "Detection delay value=" + (n/10m) + " s";
            case "Radar-MD5G20/104": case "USB-Light/7": return "Illuminance value=" + n + " lx";
            case "TH06-1-2/1": return "Temperature value=" + (n/10m) + " \u00b0C";
            case "TH06-1-2/2": return "Humidity value=" + n + " %";
            case "USB-Light/6": return "Light band code=" + n;
            case "USB-Light/101": return "Find me state=" + n;
            default: return "";
        }
    }

    static void Replay()
    {
        Dictionary<string, Profile> byFile = new Dictionary<string, Profile>();
        foreach (string file in Directory.GetFiles("project/profiles", "*.xml"))
            byFile.Add(Path.GetFileNameWithoutExtension(file), new Profile(file));
        List<Profile> profiles = new List<Profile>(byFile.Values);
        Dictionary<string, bool> covered = new Dictionary<string, bool>();
        Dictionary<string, bool> files = new Dictionary<string, bool>();
        ProductReport mixed = new ProductReport();
        int valid = 0, annotations = 0, automatic = 0, matches = 0;
        foreach (string line in File.ReadAllLines("tests/Captures.tsv"))
        {
            if (line.StartsWith("Sample\t")) continue;
            string[] r = line.Split('\t');
            string path = "project/samples/" + r[0];
            files.Add(path, true);
            byte[] data = r[1] == "bin" ? File.ReadAllBytes(path) : FrameReader.ParseHex(File.ReadAllText(path));
            List<byte[]> frames = new FrameReader().Feed(data, data.Length, true);
            ProductReport product = new ProductReport();
            int count = 0;
            foreach (byte[] frame in frames)
            {
                product.Observe(frame);
                mixed.Observe(frame);
                if (FrameReader.Valid(frame)) count++;
            }
            Check(count == int.Parse(r[4]), path + " frames " + count);
            valid += count;
            Profile match = product.Match(profiles);
            Check(match == (r[3] == "-" ? null : byFile[r[3]]), path + " product " + product.Identity);
            if (match != null)
            {
                matches++;
                profiles.Add(match);
                Check(product.Match(profiles) == null, "Ambiguous profile");
                profiles.RemoveAt(profiles.Count - 1);
            }
            if (r[2] == "-") continue;
            Profile manual = byFile[r[2]];
            SortedDictionary<int, int> seen = new SortedDictionary<int, int>();
            foreach (byte[] frame in frames)
            {
                Packet packet = new Packet(frame, Family.Auto);
                if (!packet.Valid || packet.Warning.Length != 0) continue;
                foreach (Point p in packet.Points)
                {
                    string result = manual.Describe(p);
                    Check(result == Expected(r[2], p), path + " DP" + p.Id + " " + p.Hex + " " + result);
                    if (result == "") continue;
                    if (!seen.ContainsKey(p.Id)) seen[p.Id] = 0;
                    seen[p.Id]++;
                    covered[r[2] + "/" + p.Id] = true;
                    annotations++;
                    if (match != null) automatic++;
                }
            }
            List<string> totals = new List<string>();
            foreach (KeyValuePair<int,int> kv in seen) totals.Add(kv.Key + ":" + kv.Value);
            string actual = totals.Count == 0 ? "-" : String.Join(",", totals.ToArray());
            Check(actual == r[5], path + " counts " + actual + " expected " + r[5]);
        }
        Check(files.Count == Directory.GetFiles("project/samples").Length, "Incomplete sample manifest");
        Check(mixed.Conflict && mixed.Match(profiles) == null, "Mixed products");
        Check(covered.Count == 24, "Mapping coverage");
        Console.WriteLine("PASS {0} files, {1} valid frames, {2} mapped DPs, {3} annotations, {4} automatic in {5} files",
            files.Count, valid, covered.Count, annotations, automatic, matches);
    }

    // Parser boundaries only. These fixtures make no claims about devices.
    static string Decode(string fields, string hex)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "<Profile name='test' version='1'><DP id='1' type='0' name='x'>" +
                fields + "</DP></Profile>");
            return new Profile(path).Describe(new Point { Id = 1, Type = 0, Data = FrameReader.ParseHex(hex) });
        }
        finally { File.Delete(path); }
    }

    static void Main()
    {
        System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        Replay();
        string signed = "<Field name='v' signed='true' bytes='{0}'/>";
        for (int i = 1; i <= 4; i++)
        {
            string field = String.Format(signed, i);
            Check(Decode(field, new string('F', i*2)) == "x v=-1", "sign extension");
            Check(Decode(field, "8" + new string('0', i*2-1)) == "x v=" + (-(1L << (8*i-1))), "minimum");
        }
        string minutes = "<Field name='v' bytes='2' format='minutes'/>";
        string clock = minutes.Replace("minutes", "hourMinute");
        Check(Decode(minutes, "059F") == "x v=23:59" && Decode(clock, "173B") == "x v=23:59", "clock");
        Check(Decode(minutes, "05A0").Contains("mismatch") && Decode(clock, "003C").Contains("mismatch"), "invalid time");
        string days = "<Field name='v' bytes='1' format='weekdays' firstDay='Sun'/>";
        Check(Decode(days, "41") == "x v=Sun|Sat" && Decode(days, "80").Contains("mismatch"), "days");
        Check(Decode(days.Replace("weekdays","weekday"), "01") == "x v=Mon", "weekday");
        string week = "<Repeat count='14' firstDay='Mon' slotsPerDay='2'>" + clock + "</Repeat>";
        Check(Decode(week, new string('0',56)).EndsWith("[Sun #2 v=00:00]"), "weekly slots");
        Check(Decode(week, new string('0',52)).Contains("mismatch"), "short week");
        string flags = "<Field name='v' bytes='4' format='flags'><Bit index='31' name='top'/></Field>";
        Check(Decode(flags, "80000001") == "x v=bit0|top", "unknown bits");
        foreach (string invalid in new string[] { week.Replace("14","13"), flags.Replace("31","32"),
            days.Replace("Sun","?"), clock.Replace("hourMinute","typo"), minutes.Replace("2","1") })
        {
            try { Decode(invalid, "00"); throw new Exception("Accepted " + invalid); }
            catch (FormatException) { }
        }
        Console.WriteLine("PASS parser boundaries");
    }
}

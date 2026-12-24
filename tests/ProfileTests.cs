using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TuyaMCUAnalyzer;

class ProfileTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static byte[] ProductFrame(int version, string body, bool valid)
    {
        byte[] data = Encoding.UTF8.GetBytes(body);
        byte[] frame = new byte[data.Length + 7];
        frame[0] = 0x55; frame[1] = 0xaa; frame[2] = (byte)version; frame[3] = 1;
        frame[4] = (byte)(data.Length >> 8); frame[5] = (byte)data.Length;
        Buffer.BlockCopy(data, 0, frame, 6, data.Length);
        int sum = 0;
        for (int i = 0; i < frame.Length - 1; i++) sum += frame[i];
        frame[frame.Length - 1] = (byte)(sum + (valid ? 0 : 1));
        return frame;
    }

    // Expected profile rendering for each mapped observation in Captures.tsv.
    static string Expected(string key, Point p)
    {
        int n = p.Number;
        switch (key + "/" + p.Id)
        {
            case "AT4PBW/16": return "DP16 state=" + n;
            case "Neo-NAS-DM01W/1": return "Power state=" + n;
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
            case "Hiking-DTS238-7-60A/9": return "DP9 countdown candidate value=" + n;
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
        Dictionary<string, bool> covered = new Dictionary<string, bool>();
        Dictionary<string, bool> files = new Dictionary<string, bool>();
        ProductReport mixed = new ProductReport();
        int valid = 0, annotations = 0;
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
            if (r[3] != "-")
                Check(product.Identity == byFile[r[3]].Identity && !product.Conflict && !product.Unsupported,
                    path + " observed product differs from profile");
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
                }
            }
            List<string> totals = new List<string>();
            foreach (KeyValuePair<int,int> kv in seen) totals.Add(kv.Key + ":" + kv.Value);
            string actual = totals.Count == 0 ? "-" : String.Join(",", totals.ToArray());
            Check(actual == r[5], path + " counts " + actual + " expected " + r[5]);
        }
        Check(files.Count == Directory.GetFiles("project/samples").Length, "Incomplete sample manifest");
        Check(mixed.Conflict, "Mixed products");
        Check(covered.Count == 24, "Mapping coverage");
        Console.WriteLine("PASS {0} files, {1} valid frames, {2} mapped DPs, {3} annotations",
            files.Count, valid, covered.Count, annotations);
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
        Check(Decode("<Field name='v' bytes='2'/>", "059F") == "x v=1439", "unsigned big endian");
        foreach (string invalid in new string[] {
            "<Field name='v' bytes='1' format='flags'/>",
            "<Field name='v' bytes='1' format='weekday' firstDay='Mon'/>",
            "<Field name='v' bytes='1' unknown='true'/>",
            "<Field name='v' bytes='1'><Bit index='0' name='x'/></Field>" })
        {
            try { Decode(invalid, "00"); throw new Exception("Accepted " + invalid); }
            catch (FormatException) { }
        }
        foreach (string invalid in new string[] {
            "<Field name='v' bytes='1' scale='0'/>",
            "<Field name='v' bytes='1' scale='-1'/>",
            "<Field name='v' bytes='1' scale='0.000000001'/>",
            "<Field name='v' bytes='1' scle='0.1'/>",
            "<Field name='v' bytes='5'/>",
            "<Field name='v' bytes='1'><Unexpected/></Field>"
        })
        {
            try { Decode(invalid, "00"); throw new Exception("Accepted " + invalid); }
            catch (FormatException) { }
        }

        ProductReport product = new ProductReport();
        Check(product.Observe(ProductFrame(3,
            "{\"p\":\"product_1\",\"v\":\"1.0.0\",\"m\":0,\"low\":false,\"extra\":null}", true)) &&
            product.Identity == "3/product_1/1.0.0" && !product.Unsupported && !product.Conflict,
            "primitive product extensions");
        ProductReport nested = new ProductReport();
        Check(nested.Observe(ProductFrame(3,
            "{\"p\":\"product_1\",\"v\":\"1.0.0\",\"ma\":[{\"t\":10}]}", true)) &&
            nested.Unsupported && nested.Identity == null, "nested product fields unsupported");
        Check(!product.Observe(ProductFrame(3, "{\"p\":\"product_2\",\"v\":\"1.0.0\"}", false)) &&
            !product.Conflict, "bad product checksum ignored");
        ProductReport malformed = new ProductReport();
        Check(malformed.Observe(ProductFrame(3, "{\"p\":\"product_1\",\"v\":\"1.0.0\",}", true)) &&
            malformed.Unsupported && malformed.Identity == null && !malformed.Conflict,
            "invalid product JSON is unsupported");
        Check(malformed.Observe(ProductFrame(3, "{\"p\":\"product_1\",\"v\":\"1.0.0\"}", true)) &&
            malformed.Unsupported && malformed.Identity == "3/product_1/1.0.0",
            "valid identity follows unsupported report");
        Check(malformed.Observe(ProductFrame(3, "{\"p\":\"product_2\",\"v\":\"1.0.0\"}", true)) &&
            malformed.Conflict, "conflicting valid identity");
        ProductReport duplicate = new ProductReport();
        Check(duplicate.Observe(ProductFrame(3,
            "{\"p\":\"product_1\",\"p\":\"product_2\",\"v\":\"1.0.0\"}", true)) &&
            duplicate.Unsupported && duplicate.Identity == null, "duplicate identity key unsupported");
        Console.WriteLine("PASS parser boundaries");
    }
}

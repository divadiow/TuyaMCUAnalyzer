using System;
using System.Collections.Generic;
using System.IO;
using TuyaMCUAnalyzer;

class ProtocolTests
{
    static int checks;
    static void Check(bool ok, string description)
    {
        checks++;
        if (!ok) throw new Exception(description);
    }
    static byte[] Frame(int v, int cmd, string payload)
    {
        byte[] data = FrameReader.ParseHex(payload);
        byte[] b = new byte[data.Length + 7];
        b[0] = 85;
        b[1] = 170;
        b[2] = (byte)v;
        b[3] = (byte)cmd;
        b[4] = (byte)(data.Length >> 8);
        b[5] = (byte)data.Length;
        data.CopyTo(b, 6);
        int sum = 0;
        foreach (byte value in b) sum += value;
        b[b.Length-1] = (byte)(sum & 255);
        return b;
    }
    static Packet Decode(int v, int cmd, string data)
    {
        return new Packet(Frame(v, cmd, data), Family.Auto);
    }
    static void Main()
    {
        Profile light = new Profile("project/DP-Light.xml");
        const string pair = "140100010116020004000001F4";
        foreach (int command in new int[] {6,7,0x22})
        {
            Packet p = Decode(command == 6 ? 0 : 3, command, pair);
            Check(p.Points.Count == 2 && p.Points[1].Number == 500, "multi-DP");
            Check(light.Describe(p.Points[0]).Contains("light is on") &&
                  light.Describe(p.Points[1]).Contains("50%"), "light");
        }
        Check(Decode(0,7,pair).Points.Count == 2, "v0 status");
        Check(Decode(0,5,pair).Points.Count == 2, "legacy report");
        Check(Decode(0,8,"01180B03103537"+pair).Points.Count == 2, "legacy timestamp");
        Check(Decode(0,6,"01180B03103537").Info.Contains("2024-11-03"), "legacy time");
        Check(Decode(0,5,"01").Points.Count == 0, "pairing");
        Check(new Packet(Frame(0,5,pair),Family.Standard).Points.Count == 0, "force standard");
        Check(Decode(0,0x10,"0102"+pair).Points.Count == 2, "old cache");
        Check(Decode(0,0x90,"0102"+pair).Points.Count == 2, "new cache");
        Check(Decode(3,0x90,"021416").Info.Contains("1416"), "requested IDs");
        Check(Decode(0,0x90,"0100").Points.Count == 0, "empty response");
        Check(Decode(0,0x90,"0101"+pair).Warning.Length != 0, "cache mismatch");
        Packet record = Decode(3,0x34,"0B01011602160B162102020004000000640304000103");
        Check(record.Info.Contains("2022-02-22 11:22:33") && record.Points.Count == 2 &&
            record.Points[0].Number == 100 && record.Points[1].Number == 3, "Tuya record");
        Check(Decode(0,0x34,"0B00").Info.Contains("ACK"), "record ack");
        Check(Decode(3,0x34,"0B01").Warning != "", "short record");
        Check(Decode(3,0x34,"04").Points.Count == 0, "reset service");
        Check(Decode(3,7,"0101000201").Points.Count == 0, "no checksum borrowing");
        Check(Decode(3,7,"").Warning != "", "empty report");
        Check(Decode(3,7,pair+"03").Points.Count == 0, "trailing partial unit");
        Check(light.Describe(Decode(3,7,"1402000400000001").Points[0]).Contains("mismatch"), "wrong type");
        Packet wrong = Decode(3,7,"16010001011504000100");
        Check(wrong.Points.Count == 2 && light.Describe(wrong.Points[0]).Contains("mismatch"), "no cross-DP read");
        Check(light.Describe(Decode(3,7,"1803000C585858585858585858585858").Points[0]).Contains("mismatch"), "invalid HSV");
        Point text = Decode(3,7,"01030003414243").Points[0];
        Check(text.Value(false) == "ABC" && text.Value(true) == "414243", "string options");
        Check(Decode(3,7,"01020004FFFFFFFF").Points[0].Number == -1, "negative");
        Check(Decode(3,7,"010500020100").Points[0].Number == 256, "bitmap");
        byte[] longFrame = Frame(3,7,"010000FC" + new string('0',504));
        FrameReader reader = new FrameReader();
        for (int i = 0; i < longFrame.Length; i++)
        {
            List<byte[]> got = reader.Feed(new byte[] { longFrame[i] }, 1, false);
            Check(got.Count == (i == longFrame.Length-1 ? 1 : 0), "split header or payload");
            if (got.Count > 0) Check(new Packet(got[0], Family.Auto).Points[0].Data.Length == 252, "16-bit");
        }
        byte[] stream = FrameReader.ParseHex("0x55 aa 00 00 00 00 ff55aa00000000ff");
        Check(reader.Feed(stream, stream.Length, true).Count == 2, "concatenated frames");
        stream[6] = 1;
        Check(!new Packet(reader.Feed(stream, stream.Length, true)[0], Family.Auto).Valid, "checksum");
        int rgb = 0, cache = 0;
        foreach (string file in new string[] {"rgb.hw5-on-off.txt", "batteryPowered_rxtx_dpCache0x10.txt"})
            foreach (string line in File.ReadAllLines("project/samples/" + file))
            {
                if (!line.StartsWith("55")) continue;
                Packet packet = new Packet(FrameReader.ParseHex(line), Family.Auto);
                Check(packet.Valid, line);
                if (file.StartsWith("rgb"))
                {
                    rgb++;
                    foreach (Point p in packet.Points)
                        if (p.Id != 101) Check(light.Describe(p).Length > 0 && !light.Describe(p).Contains("mismatch"), "RGB sample");
                }
                else if (packet.Points.Count == 2) cache++;
            }
        Check(rgb == 37 && cache == 1, "capture counts");
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "<Profile version='1' name='test'><Command id='7' name='test' version='3'><Repeat><Field name='byte' bytes='1'/></Repeat></Command></Profile>");
            Check(new Profile(path).Command(Frame(3,7,"0102")).Contains("[ byte=1] [ byte=2]"), "repeat offsets");
            foreach (string xml in new string[] { "<", "<Profile/>", "<!DOCTYPE x><Profile/>",
                "<Profile name='X' version='1'><DP name='Y' type='2' id='1'><Repeat/></DP></Profile>" })
            {
                File.WriteAllText(path, xml);
                bool failed = false;
                try { new Profile(path); } catch (FormatException) { failed = true; } catch (System.Xml.XmlException) { failed = true; }
                Check(failed, "bad profile");
            }
        }
        finally { File.Delete(path); }
        Random rng = new Random(42);
        for (int i = 0; i < 10000; i++)
        {
            byte[] data = new byte[rng.Next(80)];
            rng.NextBytes(data);
            Packet p = Decode(i%2 == 0 ? 0 : 3, new int[]{5,6,7,8,16,34,52,144}[i%8], BitConverter.ToString(data));
            foreach (Point dp in p.Points) light.Describe(dp);
        }
        Console.WriteLine("Passed {0} checks and 10000 random payloads", checks);
    }
}

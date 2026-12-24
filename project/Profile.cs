using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace TuyaMCUAnalyzer
{
    // Optional annotations only. A profile cannot change framing, DP boundaries or tracking.
    internal sealed class Profile
    {
        public readonly string Name;
        public readonly string Identity;
        readonly Dictionary<int, Layout> points = new Dictionary<int, Layout>();
        readonly Dictionary<int, Layout> commands = new Dictionary<int, Layout>();
        readonly Dictionary<string, Dictionary<uint, string>> enums =
            new Dictionary<string, Dictionary<uint, string>>();

        sealed class Field
        {
            public string Name, Unit;
            public int Size;
            public bool Ascii, Signed;
            public int FirstDay;
            public string Format;
            public Dictionary<int, string> Bits;
            public decimal Scale = 1;
            public Dictionary<uint, string> Values;
        }

        sealed class Layout
        {
            public string Name;
            public int Type, Size, BlockSize, Count, SlotsPerDay, FirstDay;
            public List<Field> Fields = new List<Field>(), Block = new List<Field>();
        }

        static string Required(XmlElement e, string key)
        {
            string value = e.GetAttribute(key).Trim();
            if (value.Length == 0 || value.Length > 128) throw new FormatException("Invalid " + key);
            return value;
        }

        static int ReadByte(XmlElement e, string key)
        {
            return byte.Parse(Required(e, key), CultureInfo.InvariantCulture);
        }

        // Weekday order is profile-defined. No implicit calendar or bit polarity.
        static readonly string[] Days = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

        static int FirstDay(XmlElement e)
        {
            int day = Array.IndexOf(Days, Required(e, "firstDay"));
            if (day < 0) throw new FormatException("Expected Mon through Sun");
            return day;
        }

        static int Positive(XmlElement e, string attribute)
        {
            int n = ReadByte(e, attribute);
            if (n == 0) throw new FormatException("Expected positive " + attribute);
            return n;
        }

        static void ReadFormat(XmlElement e, Field f)
        {
            f.Signed = e.HasAttribute("signed") && bool.Parse(Required(e, "signed"));
            f.Format = e.GetAttribute("format");
            if (f.Signed && (f.Ascii || f.Values != null || f.Format != ""))
                throw new FormatException("Signed fields must be binary numbers");
            if (f.Format != "" && (f.Values != null || f.Ascii || e.HasAttribute("scale") || f.Unit != ""))
                throw new FormatException("Formatted fields require unscaled binary input");
            if (f.Format != "flags" && e.SelectNodes("*").Count != 0)
                throw new FormatException("Unexpected Field child");
            switch (f.Format)
            {
                case "": break;
                case "minutes": case "hourMinute":
                    if (f.Size != 2) throw new FormatException("Clock fields need two bytes");
                    break;
                case "weekday": case "weekdays":
                    if (f.Size != 1) throw new FormatException("Weekday fields need one byte");
                    f.FirstDay = FirstDay(e);
                    break;
                case "flags":
                    f.Bits = new Dictionary<int, string>();
                    foreach (XmlElement bit in e.SelectNodes("*"))
                    {
                        int index = ReadByte(bit, "index");
                        if (bit.Name != "Bit" || index >= f.Size * 8)
                            throw new FormatException("Invalid bit definition");
                        f.Bits.Add(index, Required(bit, "name"));
                    }
                    if (f.Bits.Count == 0) throw new FormatException("Missing bit definitions");
                    break;
                default: throw new FormatException("Unknown field format");
            }
        }

        static string FormatValue(Field f, uint value)
        {
            switch (f.Format)
            {
                case "minutes": case "hourMinute":
                    uint h = f.Format == "minutes" ? value / 60 : value >> 8;
                    uint m = f.Format == "minutes" ? value % 60 : value & 255;
                    if (h > 23 || m > 59) return null;
                    return String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", h, m);
                case "weekday":
                    if (value > 6) return null;
                    return Days[(f.FirstDay + (int)value) % 7];
                case "weekdays": case "flags":
                    if (f.Format == "weekdays" && value > 127) return null;
                    List<string> flags = new List<string>();
                    for (int bit = 0; bit < 8 * f.Size; bit++)
                    {
                        if ((value & (1u << bit)) == 0) continue;
                        string name;
                        if (f.Format == "weekdays") name = Days[(f.FirstDay + bit) % 7];
                        else if (!f.Bits.TryGetValue(bit, out name)) name = "bit" + bit;
                        flags.Add(name);
                    }
                    return flags.Count == 0 ? "0" : String.Join("|", flags.ToArray());
                default:
                    string label;
                    if (f.Values != null && f.Values.TryGetValue(value, out label)) return label;
                    long number = value;
                    if (f.Signed && (value & (1u << (8 * f.Size - 1))) != 0)
                        number -= 1L << (8 * f.Size);
                    return (number * f.Scale).ToString("0.########", CultureInfo.InvariantCulture) + f.Unit;
            }
        }

        int ReadFields(XmlElement parent, List<Field> fields)
        {
            int size = 0;
            foreach (XmlElement e in parent.SelectNodes("Field"))
            {
                Field f = new Field();
                f.Name = Required(e, "name");
                f.Size = ReadByte(e, "bytes");
                f.Ascii = e.HasAttribute("asciiHex") && bool.Parse(e.GetAttribute("asciiHex"));
                if (f.Size < 1 || f.Size > (f.Ascii ? 8 : 4)) throw new FormatException("Invalid field size");
                if (e.HasAttribute("enum") && !enums.TryGetValue(Required(e, "enum"), out f.Values))
                    throw new FormatException("Undefined enum");
                if (e.HasAttribute("scale"))
                    f.Scale = decimal.Parse(Required(e, "scale"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                if (f.Scale > 1000000) throw new FormatException("Scale out of range");
                f.Unit = e.GetAttribute("unit");
                if (f.Unit.Length > 32) throw new FormatException("Unit too long");
                ReadFormat(e, f);
                fields.Add(f);
                size += f.Size;
            }
            return size;
        }

        public Profile(string path)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            XmlReaderSettings settings = new XmlReaderSettings();
#pragma warning disable 618 // .NET 2.0 predates DtdProcessing
            settings.ProhibitDtd = true;
#pragma warning restore 618
            settings.XmlResolver = null;
            using (FileStream stream = File.OpenRead(path))
            {
                if (stream.Length > 524288) throw new FormatException("Profile too large");
                using (XmlReader reader = XmlReader.Create(stream, settings)) doc.Load(reader);
            }
            XmlElement root = doc.DocumentElement;
            if (root.Name != "Profile" || root.GetAttribute("version") != "1")
                throw new FormatException("Expected a version 1 Profile");
            Name = Required(root, "name");
            if (root.HasAttribute("pid") || root.HasAttribute("firmware") || root.HasAttribute("protocol"))
            {
                string pid = Required(root, "pid");
                string firmware = Required(root, "firmware");
                if (pid.IndexOf('/') >= 0 || firmware.IndexOf('/') >= 0)
                    throw new FormatException("Invalid product identity");
                Identity = ReadByte(root, "protocol") + "/" + pid + "/" + firmware;
            }
            foreach (XmlElement e in root.SelectNodes("Enum"))
            {
                Dictionary<uint, string> values = new Dictionary<uint, string>();
                foreach (XmlElement v in e.SelectNodes("Value"))
                    values.Add(uint.Parse(Required(v, "value"), CultureInfo.InvariantCulture), Required(v, "name"));
                enums.Add(Required(e, "name"), values);
            }
            foreach (XmlElement e in root.SelectNodes("*"))
            {
                if (e.Name == "Enum") continue;
                if (e.Name != "DP" && e.Name != "Command") throw new FormatException("Unknown element " + e.Name);
                Layout l = new Layout();
                l.Name = Required(e, "name");
                int id = ReadByte(e, "id");
                l.Size = ReadFields(e, l.Fields);
                if (e.SelectNodes("Repeat").Count > 1 || e.SelectSingleNode("*[not(self::Field or self::Repeat)]") != null)
                    throw new FormatException("Invalid layout");
                XmlElement block = e.SelectSingleNode("Repeat") as XmlElement;
                if (block != null)
                {
                    if (block.SelectSingleNode("following-sibling::*") != null)
                        throw new FormatException("Repeat must be last");
                    if (block.HasAttribute("count")) l.Count = Positive(block, "count");
                    if (block.HasAttribute("slotsPerDay") || block.HasAttribute("firstDay"))
                    {
                        l.SlotsPerDay = Positive(block, "slotsPerDay");
                        l.FirstDay = FirstDay(block);
                        if (l.Count != 7 * l.SlotsPerDay)
                            throw new FormatException("Weekly schedule must contain seven days");
                    }
                    l.BlockSize = ReadFields(block, l.Block);
                    if (l.BlockSize == 0 || block.SelectSingleNode("*[not(self::Field)]") != null)
                        throw new FormatException("Invalid repeat");
                }
                if (e.Name == "DP")
                {
                    l.Type = ReadByte(e, "type");
                    if (l.Type > 5) throw new FormatException("Unknown DP type");
                    points.Add(id, l);
                }
                else commands.Add(ReadByte(e, "version") * 256 + id, l);
            }
            if (points.Count + commands.Count == 0) throw new FormatException("Empty profile");
        }

        static bool Append(StringBuilder output, List<Field> fields, byte[] data, ref int offset)
        {
            foreach (Field f in fields)
            {
                uint value = 0;
                for (int i = 0; i < f.Size; i++)
                {
                    byte b = data[offset++];
                    if (f.Ascii)
                    {
                        int digit = "0123456789ABCDEF".IndexOf(char.ToUpperInvariant((char)b));
                        if (digit < 0) return false;
                        value = value * 16 + (uint)digit;
                    }
                    else value = value * 256 + b;
                }
                string label = FormatValue(f, value);
                if (label == null) return false;
                output.Append(" ").Append(f.Name).Append("=").Append(label);
                if (output.Length > 4096) return false;
            }
            return true;
        }

        static string Describe(Layout l, byte[] data, int offset, int size)
        {
            int rest = size - l.Size;
            if (rest < 0 || (l.Count > 0 && rest != l.Count * l.BlockSize) || (l.BlockSize == 0 ? rest != 0 : rest % l.BlockSize != 0))
                return "Profile length mismatch";
            StringBuilder s = new StringBuilder(l.Name);
            if (!Append(s, l.Fields, data, ref offset)) return "Profile value mismatch";
            for (int i = 0; i < rest; i += l.BlockSize)
            {
                s.Append(" [");
                if (l.SlotsPerDay != 0)
                {
                    int slot = i / l.BlockSize;
                    s.Append(Days[(l.FirstDay + slot / l.SlotsPerDay) % 7]);
                    s.Append(" #").Append(1 + slot % l.SlotsPerDay);
                }
                if (!Append(s, l.Block, data, ref offset)) return "Profile value mismatch";
                s.Append("]");
            }
            return s.ToString();
        }

        public string Describe(Point p)
        {
            Layout l;
            if (!points.TryGetValue(p.Id, out l)) return "";
            if (!p.Standard || p.Type != l.Type) return "Profile type or size mismatch";
            return Describe(l, p.Data, 0, p.Data.Length);
        }

        public string Command(byte[] frame)
        {
            Layout l;
            return commands.TryGetValue(frame[2] * 256 + frame[3], out l)
                ? Describe(l, frame, 6, frame.Length - 7) : "";
        }
    }

    // Product reports are scoped to a single file, paste or live UART session.
    // Only recognise the flat product object used by the recorded devices.
    internal sealed class ProductReport
    {
        public string Identity { get; private set; }
        public bool Conflict { get; private set; }

        static string ReadIdentity(byte[] frame)
        {
            if (frame.Length > 1031) return null;
            string body = Encoding.UTF8.GetString(frame, 6, frame.Length - 7).Trim();
            if (body.Length < 2 || body[0] != '{' || body[body.Length - 1] != '}') return null;
            Dictionary<string, string> parts = new Dictionary<string, string>();
            foreach (string pair in body.Substring(1, body.Length - 2).Split(','))
            {
                Match m = Regex.Match(pair, @"\A\s*""([a-zA-Z0-9_]+)""\s*:\s*(?:""([a-zA-Z0-9_.-]+)""|[0-9]+)\s*\z");
                if (!m.Success || parts.ContainsKey(m.Groups[1].Value)) return null;
                parts.Add(m.Groups[1].Value, m.Groups[2].Value);
            }
            string pid, version;
            if (!parts.TryGetValue("p", out pid) || !parts.TryGetValue("v", out version) ||
                pid.Length == 0 || version.Length == 0) return null;
            return frame[2] + "/" + pid + "/" + version;
        }

        public bool Observe(byte[] frame)
        {
            if (Conflict || frame.Length <= 7 || frame[3] != 1 || !FrameReader.Valid(frame)) return false;
            string key = ReadIdentity(frame);
            if (key == null || (Identity != null && Identity != key)) Conflict = true;
            else if (Identity == key) return false;
            else Identity = key;
            return true;
        }

        public Profile Match(List<Profile> profiles)
        {
            if (Conflict || Identity == null) return null;
            Profile match = null;
            foreach (Profile candidate in profiles)
            {
                if (candidate.Identity != Identity) continue;
                if (match != null) return null;
                match = candidate;
            }
            return match;
        }
    }
}

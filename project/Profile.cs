using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace TuyaMCUAnalyzer
{
    // Optional annotations only. A profile cannot change framing, DP boundaries or tracking.
    internal sealed class Profile
    {
        public readonly string Name;
        readonly Dictionary<int, Layout> points = new Dictionary<int, Layout>();
        readonly Dictionary<int, Layout> commands = new Dictionary<int, Layout>();
        readonly Dictionary<string, Dictionary<uint, string>> enums =
            new Dictionary<string, Dictionary<uint, string>>();

        sealed class Field
        {
            public string Name, Unit;
            public int Size;
            public bool Ascii;
            public decimal Scale = 1;
            public Dictionary<uint, string> Values;
        }

        sealed class Layout
        {
            public string Name;
            public int Type, Size, BlockSize;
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
                string label;
                if (f.Values == null || !f.Values.TryGetValue(value, out label))
                    label = (value * f.Scale).ToString("0.########", CultureInfo.InvariantCulture) + f.Unit;
                output.Append(" ").Append(f.Name).Append("=").Append(label);
                if (output.Length > 4096) return false;
            }
            return true;
        }

        static string Describe(Layout l, byte[] data, int offset, int size)
        {
            int rest = size - l.Size;
            if (rest < 0 || (l.BlockSize == 0 ? rest != 0 : rest % l.BlockSize != 0))
                return "Profile length mismatch";
            StringBuilder s = new StringBuilder(l.Name);
            if (!Append(s, l.Fields, data, ref offset)) return "Profile value mismatch";
            for (int i = 0; i < rest; i += l.BlockSize)
            {
                s.Append(" [");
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
}

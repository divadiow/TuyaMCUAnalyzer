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
            public decimal Scale = 1;
            public Dictionary<uint, string> Values;
        }

        sealed class Layout
        {
            public string Name;
            public int Type, Size, BlockSize, Count;
            public List<Field> Fields = new List<Field>(), Block = new List<Field>();
        }

        static string Required(XmlElement e, string key)
        {
            string value = e.GetAttribute(key).Trim();
            if (value.Length == 0 || value.Length > 128) throw new FormatException("Invalid " + key);
            return value;
        }

        static void AllowAttributes(XmlElement e, params string[] allowed)
        {
            foreach (XmlAttribute attribute in e.Attributes)
            {
                bool found = false;
                foreach (string name in allowed)
                    if (attribute.Name == name) { found = true; break; }
                if (!found) throw new FormatException("Unknown " + e.Name + " attribute " + attribute.Name);
            }
        }

        static int ReadByte(XmlElement e, string key)
        {
            return byte.Parse(Required(e, key), CultureInfo.InvariantCulture);
        }

        static void ValidateField(XmlElement e, Field f)
        {
            AllowAttributes(e, "name", "bytes", "asciiHex", "enum", "scale", "unit", "signed");
            f.Signed = e.HasAttribute("signed") && bool.Parse(Required(e, "signed"));
            if (f.Signed && (f.Ascii || f.Values != null))
                throw new FormatException("Signed fields must be binary numbers");
            if (e.SelectNodes("*").Count != 0) throw new FormatException("Unexpected Field child");
        }

        static string FormatValue(Field f, uint value)
        {
            string label;
            if (f.Values != null && f.Values.TryGetValue(value, out label)) return label;
            long number = value;
            if (f.Signed && (value & (1u << (8 * f.Size - 1))) != 0)
                number -= 1L << (8 * f.Size);
            return (number * f.Scale).ToString("0.########", CultureInfo.InvariantCulture) + f.Unit;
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
                if (f.Scale <= 0 || f.Scale > 1000000 || Decimal.Round(f.Scale, 8) != f.Scale)
                    throw new FormatException("Scale out of range or precision");
                f.Unit = e.GetAttribute("unit");
                if (f.Unit.Length > 32) throw new FormatException("Unit too long");
                ValidateField(e, f);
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
            AllowAttributes(root, "name", "version", "pid", "firmware", "protocol");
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
                foreach (XmlElement child in e.SelectNodes("*"))
                    if (child.Name != "Value") throw new FormatException("Invalid enum entry");
                AllowAttributes(e, "name");
                Dictionary<uint, string> values = new Dictionary<uint, string>();
                foreach (XmlElement v in e.SelectNodes("Value"))
                {
                    if (v.SelectSingleNode("*") != null) throw new FormatException("Unexpected Value child");
                    AllowAttributes(v, "value", "name");
                    values.Add(uint.Parse(Required(v, "value"), CultureInfo.InvariantCulture), Required(v, "name"));
                }
                if (values.Count == 0) throw new FormatException("Empty enum");
                enums.Add(Required(e, "name"), values);
            }
            foreach (XmlElement e in root.SelectNodes("*"))
            {
                if (e.Name == "Enum") continue;
                if (e.Name != "DP" && e.Name != "Command") throw new FormatException("Unknown element " + e.Name);
                if (e.Name == "DP") AllowAttributes(e, "name", "id", "type");
                else AllowAttributes(e, "name", "id", "version");
                Layout l = new Layout();
                l.Name = Required(e, "name");
                int id = ReadByte(e, "id");
                l.Size = ReadFields(e, l.Fields);
                if (e.SelectNodes("Repeat").Count > 1 || e.SelectSingleNode("*[not(self::Field or self::Repeat)]") != null)
                    throw new FormatException("Invalid layout");
                XmlElement block = e.SelectSingleNode("Repeat") as XmlElement;
                if (block != null)
                {
                    AllowAttributes(block, "count");
                    if (block.SelectSingleNode("following-sibling::*") != null)
                        throw new FormatException("Repeat must be last");
                    if (block.HasAttribute("count")) l.Count = ReadByte(block, "count");
                    if (l.Count == 0 && block.HasAttribute("count")) throw new FormatException("Expected positive count");
                    l.BlockSize = ReadFields(block, l.Block);
                    if (l.BlockSize == 0 || block.SelectSingleNode("*[not(self::Field)]") != null)
                        throw new FormatException("Invalid repeat");
                }
                if (e.Name == "DP")
                {
                    l.Type = ReadByte(e, "type");
                    if (l.Type > 5) throw new FormatException("Unknown DP type");
                    if (l.Type != 0 && l.Type != 3)
                    {
                        int size = l.Size + l.Count * l.BlockSize;
                        if ((l.BlockSize != 0 && l.Count == 0) ||
                            (l.Type == 5 ? size != 1 && size != 2 && size != 4 : size != (l.Type == 2 ? 4 : 1)))
                            throw new FormatException("Invalid width for DP " + id);
                    }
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
        static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        public string Identity { get; private set; }
        public bool Conflict { get; private set; }
        public bool Unsupported { get; private set; }

        static string ReadIdentity(string body, int protocol)
        {
            body = body.Trim();
            if (body.Length < 2 || body[0] != '{' || body[body.Length - 1] != '}') return null;
            const string pair = @"\A\s*""(?<key>[a-zA-Z0-9_]+)""\s*:\s*(?<value>""(?:[^""\\\x00-\x1f]|\\[""\\/bfnrt]|\\u[0-9a-fA-F]{4})*""|true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)\s*\z";
            Dictionary<string, string> parts = new Dictionary<string, string>();
            string content = body.Substring(1, body.Length - 2);
            foreach (string text in content.Split(','))
            {
                Match item = Regex.Match(text, pair, RegexOptions.CultureInvariant);
                if (!item.Success) return null;
                string key = item.Groups["key"].Value;
                if (parts.ContainsKey(key)) return null;
                string value = item.Groups["value"].Value;
                parts.Add(key, value);
            }
            string pid, version;
            if (!parts.TryGetValue("p", out pid) || !parts.TryGetValue("v", out version) ||
                !Regex.IsMatch(pid, @"\A""[a-zA-Z0-9_.-]+""\z") ||
                !Regex.IsMatch(version, @"\A""[a-zA-Z0-9_.-]+""\z")) return null;
            pid = pid.Substring(1, pid.Length - 2);
            version = version.Substring(1, version.Length - 2);
            return protocol + "/" + pid + "/" + version;
        }

        public bool Observe(byte[] frame)
        {
            if (Conflict || frame.Length <= 7 || frame[3] != 1 || !FrameReader.Valid(frame)) return false;
            string key = null;
            if (frame.Length <= 1031)
            {
                try { key = ReadIdentity(StrictUtf8.GetString(frame, 6, frame.Length - 7), frame[2]); }
                catch (DecoderFallbackException) { }
            }
            if (key == null)
            {
                if (Unsupported) return false;
                Unsupported = true;
            }
            else if (Identity != null && Identity != key) Conflict = true;
            else if (Identity == key) return false;
            else Identity = key;
            return true;
        }
    }
}

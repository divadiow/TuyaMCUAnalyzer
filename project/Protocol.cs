using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace TuyaMCUAnalyzer
{
    // One framer per UART. A length includes only payload, never the checksum.
    internal sealed class FrameReader
    {
        readonly List<byte> pending = new List<byte>();
        public int Count { get { return pending.Count; } }
        public void Clear() { pending.Clear(); }

        public static string Hex(byte[] bytes, int start, int count)
        {
            return count == 0 ? "" : BitConverter.ToString(bytes, start, count).Replace("-", "");
        }

        public static bool Valid(byte[] frame)
        {
            int sum = 0;
            for (int i = 0; i < frame.Length - 1; i++) sum += frame[i];
            return (byte)(sum & 255) == frame[frame.Length - 1];
        }

        public static byte[] ParseHex(string text)
        {
            List<byte> bytes = new List<byte>();
            foreach (Match m in Regex.Matches(text, "(?i)0x|[a-f0-9]{2}"))
                if (m.Value[1] != 'x' && m.Value[1] != 'X')
                    bytes.Add(Convert.ToByte(m.Value, 16));
            return bytes.ToArray();
        }

        public List<byte[]> Feed(byte[] bytes, int count, bool end)
        {
            for (int i = 0; i < count; i++) pending.Add(bytes[i]);
            List<byte[]> frames = new List<byte[]>();
            int pos = 0;
            while (pos + 1 < pending.Count)
            {
                if (pending[pos] != 0x55 || pending[pos + 1] != 0xaa) { pos++; continue; }
                if (pending.Count - pos < 6) break;
                int size = 7 + (pending[pos + 4] << 8) + pending[pos + 5];
                if (size > pending.Count - pos)
                {
                    if (!end) break;
                    pos++;
                    continue;
                }
                byte[] frame = pending.GetRange(pos, size).ToArray();
                frames.Add(frame);
                pos += Valid(frame) ? size : 1;
            }
            if (pos + 1 == pending.Count && pending[pos] != 0x55) pos++;
            pending.RemoveRange(0, pos);
            if (end) pending.Clear();
            return frames;
        }
    }

    internal sealed class Point
    {
        public int Id, Type;
        public byte[] Data;
        public string Hex { get { return FrameReader.Hex(Data, 0, Data.Length); } }
        public string Text { get { return Encoding.UTF8.GetString(Data); } }
        public bool Numeric
        {
            get { return ((Type == 1 || Type == 4) && Data.Length == 1) || (Type == 2 && Data.Length == 4); }
        }
        public int Number
        {
            get
            {
                int value = 0;
                foreach (byte b in Data) value = (value << 8) | b;
                return value;
            }
        }
        public bool Standard
        {
            get
            {
                switch (Type)
                {
                    case 0: case 3: return true;
                    case 1: return Data.Length == 1 && Data[0] <= 1;
                    case 2: return Data.Length == 4;
                    case 4: return Data.Length == 1;
                    case 5: return Data.Length == 1 || Data.Length == 2 || Data.Length == 4;
                    default: return false;
                }
            }
        }
        public string Value(bool hexStrings)
        {
            if (Type == 3 && !hexStrings) return Text.Replace("\0", "\\0");
            if (Type == 0 || Type == 5) return "0x" + Hex;
            return Numeric ? Number.ToString() : Hex;
        }
    }

    internal enum Family { Auto, Standard, Legacy }

    internal sealed class Packet
    {
        public string Info;
        public readonly List<Point> Points = new List<Point>();
        public bool Valid;
        public bool Legacy;
        public string Warning = "";

        static string Name(int cmd, bool legacy)
        {
            if (legacy)
                switch (cmd)
                {
                    case 2: return "Network status";
                    case 3: return "Reset Wi-Fi";
                    case 4: return "Reset / pairing mode";
                    case 5: return "Real-time report";
                    case 6: return "Local time";
                    case 8: return "Stored report";
                    case 10: return "Module upgrade";
                    case 11: return "Signal strength";
                    case 12: return "MCU upgrade status";
                    case 13: return "MCU upgrade size";
                    case 14: return "MCU upgrade data";
                    case 16: return "DP cache";
                }
            switch (cmd)
            {
                case 0: return "Heartbeat";
                case 1: return "Product";
                case 2: return "Working mode";
                case 3: return "Wi-Fi state";
                case 4: return "Reset Wi-Fi";
                case 5: return "Reset / pairing mode";
                case 6: return "Set DP";
                case 7: return "Status";
                case 8: return "Query status";
                case 10: return "Start OTA";
                case 11: return "OTA data";
                case 12: return "GMT";
                case 14: return "Wi-Fi test";
                case 15: return "Module memory";
                case 0x1c: return "Local time";
                case 0x20: return "Weather subscription";
                case 0x21: return "Weather data";
                case 0x22: return "Synchronous status";
                case 0x23: return "Status ACK";
                case 0x24: return "RSSI";
                case 0x25: return "Disable heartbeat";
                case 0x2a: return "Serial pairing";
                case 0x2b: return "Network status";
                case 0x2d: return "Module MAC";
                case 0x34: return "Extended";
                case 0x37: return "Feature settings";
                case 0x90: return "Cached commands";
                case 0xf4: return "Factory reset";
                default: return "Unknown";
            }
        }

        static string Time(byte[] b, int i, bool record, bool weekday)
        {
            if (b[i] == 0) return record ? "module clock" : "time not synchronised";
            if (b[i] != 1 && !(record && b[i] == 2)) return "unknown time source";
            try
            {
                DateTime dt = new DateTime(2000 + b[i+1], b[i+2], b[i+3], b[i+4], b[i+5], b[i+6]);
                string result = dt.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
                    + (record ? (b[i] == 2 ? " GMT" : " local") : "");
                if (weekday)
                    result += " weekday=" + b[i+7] + ((b[i+7] < 1 || b[i+7] > 7) ? " (invalid)" : "");
                return result;
            }
            catch (ArgumentOutOfRangeException) { return "invalid date"; }
        }

        void Cache(byte[] b, int n)
        {
            bool old = b[3] == 0x10;
            if (!old && b[2] != 0 && b[2] != 3) { Info += " (unknown version)"; return; }
            // Both sides of the low-power protocol use version zero.
            if (old && n == 1 && b[6] == 0) { Info += " request all / failure (?)"; return; }
            if (old && n == 2 && b[6] == 1 && b[7] == 0)
            {
                Info += " empty success / request ID 00 (?)";
                return;
            }
            if (old ? n > 0 && b[6] == n - 1 : b[2] == 3)
            {
                if (n == 0 || b[6] != n - 1) Warning = "Invalid cache query";
                else Info += n == 1 ? " request all" : " request IDs " + FrameReader.Hex(b, 7, n - 1);
                return;
            }
            if ((n == 1 || (n == 2 && b[7] == 0)) && b[6] == 0)
            {
                Info += " failure response";
                return;
            }
            if (n < 2 || b[6] != 1 || (n > 2 && !Units(b, 8)) || b[7] != Points.Count)
            {
                Warning = "Invalid cache response";
                Points.Clear();
                return;
            }
            Info += " success count=" + b[7];
        }

        // Commit a sequence only after checking every boundary. Never borrow bytes
        // from the checksum, a neighbouring DP or the following UART frame.
        bool Units(byte[] b, int offset)
        {
            int end = b.Length - 1;
            if (offset >= end) return false;
            List<Point> parsed = new List<Point>();
            while (offset < end)
            {
                if (end - offset < 4) return false;
                int length = (b[offset+2] << 8) | b[offset+3];
                if (length > end - offset - 4) return false;
                Point p = new Point();
                p.Id = b[offset];
                p.Type = b[offset+1];
                p.Data = new byte[length];
                Buffer.BlockCopy(b, offset+4, p.Data, 0, length);
                parsed.Add(p);
                offset += 4 + length;
            }
            Points.AddRange(parsed);
            return true;
        }

        public Packet(byte[] b, Family family)
        {
            if (b.Length < 7 || b[0] != 85 || b[1] != 170 ||
                b.Length != 7 + (b[4] << 8) + b[5])
            {
                Info = "Invalid frame";
                return;
            }
            Valid = FrameReader.Valid(b);
            int ver = b[2], cmd = b[3], n = b.Length - 7;
            bool auto = family == Family.Auto && ver == 0;
            // A successful clock reply has a non-zero month in the high byte
            // of what would be a DP length. Failed replies can be all zero.
            bool clock = cmd == 6 && (n == 0 || (n == 8 && b[6] <= 1 &&
                (b[8] != 0 || (b[6] == 0 && BitConverter.ToInt64(b, 6) == 0))));
            Legacy = family == Family.Legacy || (auto &&
                (cmd == 0x10 || (cmd == 8 && n > 0) || cmd == 9 ||
                (cmd == 11 && n <= 2) || (cmd == 5 && n >= 4) ||
                (cmd == 7 && (n == 0 || n == 2)) ||
                clock));
            Info = Name(cmd, Legacy);
            if (auto && (cmd == 2 || cmd == 3 || cmd == 4 || (cmd == 5 && n < 4) || cmd == 11))
                Info += " / " + Name(cmd, !Legacy) + " (?)";
            bool ok = true;
            switch (cmd)
            {
                case 0:
                    if (n == 1) Info += b[6] == 0 ? " restart" : b[6] == 1 ? " normal" : " code=" + b[6];
                    break;
                case 1:
                    if (n > 0) Info += " " + Encoding.UTF8.GetString(b, 6, n).Replace("\0", "\\0");
                    break;
                case 2: case 3: case 0x2b:
                    if (n == 1 && (cmd == 0x2b || (Legacy ? cmd == 2 : cmd == 3)))
                        Info += " state=" + b[6];
                    break;
                case 5:
                    if (Legacy && n >= 4) ok = Units(b, 6);
                    else if (Legacy && n == 1) Info += " ACK result=" + b[6];
                    break;
                case 6:
                    if (!Legacy) ok = Units(b, 6);
                    else if (n == 0) Info = "Query local time";
                    else if (n == 8)
                    {
                        Info += " " + Time(b, 6, false, true);
                        if (b[6] > 1 || (b[6] == 1 && (b[13] < 1 || b[13] > 7)))
                            Warning = "Invalid clock metadata";
                    }
                    else Warning = "Unexpected clock length";
                    break;
                case 7:
                    if (Legacy && (n == 0 || n == 2))
                        Info = "Wi-Fi test" + (n == 2 ? " result=" + b[6] + " detail=" + b[7] : " request");
                    else ok = Units(b, 6);
                    break;
                case 8:
                    if (!Legacy) break;
                    if (n == 1) Info += " ACK result=" + b[6];
                    else if (n > 7)
                    {
                        Info += " " + Time(b, 6, false, false);
                        ok = Units(b, 13);
                    }
                    else Warning = "Unexpected stored report length";
                    break;
                case 9:
                    if (!Legacy) break;
                    Info = n == 0 ? "Control ACK" : "Control";
                    if (n > 0) ok = Units(b, 6);
                    break;
                case 0x10: case 0x90:
                    if (cmd == 0x90 || Legacy) Cache(b, n);
                    break;
                case 0x0c: case 0x1c:
                    if (cmd == 0x0c && Legacy) break;
                    if (n == 7 || n == 8) Info += " " + Time(b, 6, false, n == 8);
                    else if (n != 0) Warning = "Unexpected time length";
                    break;
                case 0x22:
                    ok = Units(b, 6);
                    break;
                case 0x23:
                    if (n == 1 && b[6] <= 1) Info += b[6] == 1 ? " success" : " failure";
                    else Warning = "Unexpected status ACK";
                    break;
                case 0x24:
                    if (n == 1)
                        Info += b[6] == 0 ? " unavailable" : b[6] >= 128 ?
                            " " + (b[6] - 256) + " dB" : " unknown code=" + b[6];
                    break;
                case 0x34:
                    if (n == 0) { Warning = "Missing subcommand"; break; }
                    Info += " 0x" + b[6].ToString("X2");
                    switch (b[6])
                    {
                        case 3: Info += " weather"; break;
                        case 4: Info += " enable reset notification"; break;
                        case 5: Info += " reset notification"; break;
                        case 7: Info += " module information"; break;
                        case 11:
                            if (ver == 0 && n == 2) Info += " record ACK result=" + b[7];
                            else if (ver == 3 && n >= 9)
                            {
                                Info += " record " + Time(b, 8, true, false);
                                if (b[7] != 1 || b[8] > 2) Warning = "Unexpected record metadata";
                                ok = Units(b, 15);
                            }
                            else Warning = "Unexpected record layout";
                            break;
                    }
                    break;
            }
            if (!ok) Warning = "Invalid DP data";
            if (!Valid) Warning = "Bad checksum " + Warning;
        }
    }
}

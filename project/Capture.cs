using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TuyaMCUAnalyzer
{
    // One recording, including any bytes that could not be decoded. Never
    // reconstruct the input by concatenating potentially overlapping frames.
    sealed class Capture
    {
        public sealed class Frame
        {
            public byte[] Data;
            public string Direction, Time;
        }

        public readonly string Name;
        public readonly StringBuilder Raw = new StringBuilder();
        public readonly List<Frame> Frames = new List<Frame>();
        public readonly ProductReport Product = new ProductReport();
        public Profile Profile;
        public string ProfilePath;
        public Family Family;
        public int Bytes, ValidBytes, Invalid, IgnoredLines;
        readonly FrameReader rx = new FrameReader(), tx = new FrameReader(), unknown = new FrameReader();

        public Capture(string name) { Name = name; }
        public override string ToString() { return Name; }

        public bool Blocked
        {
            get
            {
                return Profile != null && (Product.Conflict || (Profile.Identity != null &&
                    Product.Identity != null && Product.Identity != Profile.Identity));
            }
        }

        public int Pending { get { return rx.Count + tx.Count + unknown.Count; } }

        public bool Feed(byte[] data, string direction, string time, bool end)
        {
            FrameReader reader = direction == "IN" ? rx : direction == "OUT" ? tx : unknown;
            bool changed = false;
            Bytes += data.Length;
            foreach (byte[] frame in reader.Feed(data, data.Length, end))
            {
                if (FrameReader.Valid(frame)) ValidBytes += frame.Length;
                else Invalid++;
                Frames.Add(new Frame { Data = frame, Direction = direction, Time = time });
                changed |= Product.Observe(frame);
            }
            return changed;
        }

        public void Finish()
        {
            foreach (string direction in new string[] { "IN", "OUT", "?" })
                Feed(new byte[0], direction, "", true);
        }

        // Accept full byte tokens only. A timestamp such as 12:34:56 must
        // never contribute three bytes to the middle of a fragmented packet.
        static readonly Regex token = new Regex(@"^(?:0[xX])?(?:[0-9a-fA-F]{2})+$");
        static readonly char[] separators = { ' ', '\t', ',', ';', '-' };

        public void ReadText(string text)
        {
            Raw.Append(text);
            string direction = "?", time = "";
            using (StringReader lines = new StringReader(text))
            {
                string line;
                while ((line = lines.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line == "//RESYNC") { Finish(); continue; }
                    if ((line.StartsWith("//R") || line.StartsWith("//S")) &&
                        (line.Length == 3 || char.IsWhiteSpace(line[3])))
                    {
                        direction = line[2] == 'S' ? "OUT" : "IN";
                        time = line.Substring(3).Trim();
                    }
                    int comment = line.IndexOf("//", StringComparison.Ordinal);
                    if (comment >= 0) line = line.Substring(0, comment);
                    int note = line.IndexOf('(');
                    if (note >= 0) line = line.Substring(0, note);
                    StringBuilder hex = new StringBuilder();
                    bool ignored = false;
                    foreach (string word in line.Split(separators, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (token.IsMatch(word)) hex.Append(word);
                        else ignored = true;
                    }
                    if (ignored) IgnoredLines++;
                    if (hex.Length != 0) Feed(FrameReader.ParseHex(hex.ToString()), direction, time, false);
                }
            }
            Finish();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Windows.Forms;


namespace TuyaMCUAnalyzer
{
    public partial class FormTuyaMCUAnalyzer : Form
    {
        readonly IDsTracker tracker = new IDsTracker();
        readonly ToolStripComboBox sources = new ToolStripComboBox();
        readonly ToolStripMenuItem follow = new ToolStripMenuItem("Follow latest");
        readonly ToolStripMenuItem resync = new ToolStripMenuItem("Resync UART");
        SinglePort portRX, portTX;
        Capture active, live;
        int nextSource, rendered, rawLength, scanTicks;
        bool batching, redraw;

        public FormTuyaMCUAnalyzer()
        {
            InitializeComponent();
            tabPage1.FontChanged += delegate { SetCaptureMinimum(); };
            SetCaptureMinimum();
            Rectangle work = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
            ConfigureDecoder();
        }
        void SetCaptureMinimum()
        {
            // Preserve room for the input and tracker even when the scaled
            // minimum window is larger than the desktop.
            tabPage1.AutoScrollMinSize = new Size(70 * Font.Height, 36 * Font.Height);
        }

        readonly ToolStripMenuItem profiles = new ToolStripMenuItem("Profile: generic");
        readonly ToolStripMenuItem protocol = new ToolStripMenuItem("Protocol: Auto");

        readonly TrackerOrder trackerOrder = new TrackerOrder();

        sealed class TrackerOrder : IComparer<IDTracker>
        {
            public int Column, Direction = 1;

            static int CompareValues(IDTracker a, IDTracker b)
            {
                // Keep numeric and text groups separate even if a string looks numeric.
                bool aNumeric = a.intValues.Count > 0;
                bool bNumeric = b.intValues.Count > 0;
                if (aNumeric != bNumeric) return aNumeric ? -1 : 1;
                if (!aNumeric) return String.CompareOrdinal(a.Values, b.Values);
                int result = a.First.CompareTo(b.First);
                if (result != 0) return result;
                if (a.IsRange && b.IsRange) return a.Last.CompareTo(b.Last);
                if (a.IsRange != b.IsRange) return a.IsRange ? 1 : -1;
                for (int i = 1; i < Math.Min(a.Count, b.Count); i++)
                {
                    result = a.intValues[i].CompareTo(b.intValues[i]);
                    if (result != 0) return result;
                }
                return a.Count.CompareTo(b.Count);
            }

            public int Compare(IDTracker a, IDTracker b)
            {
                int result;
                switch (Column)
                {
                    case 1: result = String.CompareOrdinal(a.type.ToString(), b.type.ToString()); break;
                    case 2: result = a.Count.CompareTo(b.Count); break;
                    case 3: result = CompareValues(a, b); break;
                    case 4:
                        bool an = a.intValues.Count > 0, bn = b.intValues.Count > 0;
                        result = an != bn ? (an ? -1 : 1) : an ? a.LatestNumber.CompareTo(b.LatestNumber)
                            : String.CompareOrdinal(a.Latest, b.Latest);
                        break;
                    case 5: result = a.Changes.CompareTo(b.Changes); break;
                    case 6: result = String.CompareOrdinal(a.Role, b.Role); break;
                    case 7: result = a.Reports.CompareTo(b.Reports); break;
                    default: result = a.id.CompareTo(b.id); break;
                }
                if (result == 0) result = a.id.CompareTo(b.id);
                if (result == 0) result = ((int)a.type).CompareTo((int)b.type);
                if (result == 0) result = String.CompareOrdinal(a.Role, b.Role);
                return Direction * result;
            }
        }

        void UpdateTrackerHeaders()
        {
            string[] names = { "ID", "Type", "VCnt", "Values", "Latest", "Changes", "Role", "Seen" };
            names[trackerOrder.Column] += trackerOrder.Direction == 1 ? " ▲" : " ▼";
            for (int i = 0; i < names.Length; i++) listViewAvailableIDs.Columns[i].Text = names[i];
        }

        void ConfigureDecoder()
        {
            textBox_decode.Multiline = true;
            textBox_decode.MaxLength = 0;
            textBox_decode.ScrollBars = ScrollBars.Vertical;
            checkBoxPauseUART.Text = "Pause and discard incoming bytes";
            checkBoxPauseUART.CheckedChanged += PauseChanged;
            groupBox1.Text = "UART and datapoints";
            label4.AutoSize = false;
            label4.AutoEllipsis = true;
            label4.Size = new Size(groupBox1.ClientSize.Width - 24, listViewAvailableIDs.Top - label4.Top - 5);
            listViewAvailableIDs.Anchor |= AnchorStyles.Top | AnchorStyles.Bottom;
            CHDecoded.Width = 230;
            CHData.Width = 155;
            CHDPid.Text = "ID hex";
            listViewDecoded.Columns.Add("Command", 160);
            listViewDecoded.Columns.Add("Annotation", 195);
            listViewDecoded.Columns.Add("Frame", 65);
            listViewDecoded.Columns.Add("Time / marker", 120);
            listViewDecoded.Columns.Add("Source", 230);
            listViewDecoded.Columns.Add("Manual profile", 190);
            listViewDecoded.Columns.Add("DP #", 50);
            SetColumnOrder(listViewDecoded, new int[] { 13, 0, 3, 9, 12, 11, 8, 14, 5, 6, 7, 1, 2, 4, 10, 15, 16, 17 });
            listViewDecoded.FullRowSelect = true;
            listViewDecoded.DoubleClick += delegate {
                if (listViewDecoded.SelectedItems.Count == 0) return;
                ListViewItem row = listViewDecoded.SelectedItems[0];
                using (Form detail = new Form())
                {
                    detail.Text = "Frame details";
                    detail.Size = new Size(720, 460);
                    TextBox box = new TextBox();
                    box.Multiline = box.ReadOnly = true;
                    box.ScrollBars = ScrollBars.Vertical;
                    box.Dock = DockStyle.Fill;
                    StringBuilder text = new StringBuilder();
                    for (int i = 0; i < row.SubItems.Count; i++)
                        text.AppendLine(listViewDecoded.Columns[i].Text + "  " + row.SubItems[i].Text);
                    text.AppendLine("Frame  " + row.Tag);
                    box.Text = text.ToString();
                    detail.Controls.Add(box);
                    detail.ShowDialog(this);
                }
            };
            listViewAvailableIDs.Sorting = SortOrder.None;
            listViewAvailableIDs.FullRowSelect = true;
            listViewAvailableIDs.ShowItemToolTips = true;
            listViewAvailableIDs.Columns.Add("Latest", 77);
            listViewAvailableIDs.Columns.Add("Changes", 76);
            listViewAvailableIDs.Columns.Add("Role", 65);
            listViewAvailableIDs.Columns.Add("Seen", 55);
            int[] widths = { 38, 60, 56, 155 };
            for (int i = 0; i < widths.Length; i++) listViewAvailableIDs.Columns[i].Width = widths[i];
            SetColumnOrder(listViewAvailableIDs, new int[] { 0, 1, 6, 4, 5, 2, 3, 7 });
            listViewAvailableIDs.DoubleClick += delegate {
                if (listViewAvailableIDs.SelectedItems.Count == 0) return;
                IDTracker item = (IDTracker)listViewAvailableIDs.SelectedItems[0].Tag;
                foreach (ListViewItem row in listViewDecoded.Items)
                    if (row.SubItems[13].Text == item.LatestFrame.ToString() &&
                        row.SubItems[5].Text == item.id.ToString("X2") &&
                        row.SubItems[6].Text == ((int)item.type).ToString("X2"))
                    {
                        follow.Checked = false;
                        listViewDecoded.SelectedItems.Clear();
                        row.Selected = true;
                        row.EnsureVisible();
                        listViewDecoded.Focus();
                        break;
                    }
            };
            UpdateTrackerHeaders();
            listViewAvailableIDs.ColumnClick += delegate(object sender, ColumnClickEventArgs e) {
                trackerOrder.Direction = e.Column == trackerOrder.Column ? -trackerOrder.Direction : 1;
                trackerOrder.Column = e.Column;
                UpdateTrackerHeaders();
                listViewAvailableIDs.BeginUpdate();
                try { tracker.Display(listViewAvailableIDs, trackerOrder); }
                finally { listViewAvailableIDs.EndUpdate(); }
            };
            sources.DropDownStyle = ComboBoxStyle.DropDownList;
            sources.AutoSize = false;
            sources.Width = 260;
            sources.DropDownWidth = 560;
            sources.SelectedIndexChanged += delegate {
                active = sources.SelectedItem as Capture;
                richTextBoxSrc.Text = active == null ? "" : active.Raw.ToString();
                rawLength = active == null ? 0 : active.Raw.Length;
                refresh();
            };
            menuStrip1.Items.Add(new ToolStripLabel("Capture"));
            menuStrip1.Items.Add(sources);
            menuStrip1.Items.Add(protocol);
            foreach (Family mode in Enum.GetValues(typeof(Family)))
            {
                Family choice = mode;
                protocol.DropDownItems.Add(choice.ToString(), null, delegate {
                    if (active != null) active.Family = choice;
                    refresh();
                });
            }
            menuStrip1.Items.Add(profiles);
            DiscoverProfiles();
            follow.CheckedChanged += delegate { follow.Text = follow.Checked ? "Follow latest: on" : "Follow latest: off"; };
            follow.Checked = follow.CheckOnClick = true;
            menuStrip1.Items.Add(follow);
            menuStrip1.Items.Add(resync);
            resync.Click += delegate {
                if (live == null || live != active) return;
                live.Finish();
                live.Raw.AppendLine("//RESYNC");
                ShowLive();
            };
            FormClosed += delegate {
                if (portRX != null) portRX.closePort();
                if (portTX != null) portTX.closePort();
            };
        }

        static void SetColumnOrder(ListView view, int[] order)
        {
            for (int i = 0; i < order.Length; i++) view.Columns[order[i]].DisplayIndex = i;
        }

        void UpdateStatus()
        {
            resync.Enabled = live != null && live == active;
            profiles.Enabled = protocol.Enabled = active != null;
            protocol.Text = "Protocol: " + (active == null ? Family.Auto : active.Family);
            profiles.Text = "Profile: " + (active == null || active.Profile == null ? "generic" :
                active.Blocked ? "blocked" : active.Profile.Name);
            label3.Text = active == null ? "Open a capture, paste hex or enable UART. Double-click a row for the full frame." :
                active.Frames.Count + " frames   |   " + active.Invalid + " bad checksums   |   " +
                (active.Bytes - active.ValidBytes - active.Pending) + " bytes outside valid frames   |   " +
                active.Pending + " pending   |   " + active.IgnoredLines + " lines with ignored text";
            string identity = "No product report";
            if (active != null)
            {
                ProductReport report = active.Product;
                if (report.Conflict) identity = "Conflicting product reports";
                else if (report.Identity != null) identity = "Version / PID / firmware\n" + report.Identity;
                if (report.Unsupported) identity += "\nUnreadable product report";
                if (active.Blocked) identity += "\nProfile blocked by product mismatch";
                else if (active.Profile != null) identity += "\n" + ProfileLabel();
            }
            label4.Text = identity + "\n\nDouble-click a DP to find its latest frame.\nVCnt counts distinct values. Seen counts samples.";
        }

        string ProfileLabel()
        {
            if (active.Profile == null) return "";
            if (active.Blocked) return "Blocked: " + active.Profile.Name;
            return active.Profile.Name + (active.Profile.Identity == null || active.Product.Identity == null ||
                active.Product.Unsupported ? " (unverified)" : " (manual)");
        }

        void DiscoverProfiles()
        {
            profiles.DropDownItems.Clear();
            profiles.DropDownItems.Add("Generic", null, delegate { SelectProfile(null); });
            profiles.DropDownItems.Add(new ToolStripSeparator());
            string folder = Path.Combine(Application.StartupPath, "profiles");
            List<string> files = new List<string>();
            try
            {
                if (Directory.Exists(folder))
                    foreach (string file in Directory.GetFiles(folder))
                        if (String.Equals(Path.GetExtension(file), ".xml", StringComparison.OrdinalIgnoreCase))
                            files.Add(file);
            }
            catch (IOException) { profiles.DropDownItems.Add("Could not read profiles folder").Enabled = false; }
            catch (UnauthorizedAccessException) { profiles.DropDownItems.Add("Profiles folder inaccessible").Enabled = false; }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string path = file;
                try
                {
                    Profile candidate = new Profile(path);
                    ToolStripItem item = profiles.DropDownItems.Add(candidate.Name.Replace("&", "&&"), null,
                        delegate { SelectProfile(path); });
                    item.ToolTipText = Path.GetFileName(path) + " " + candidate.Identity;
                }
                catch (Exception ex)
                {
                    ToolStripItem invalid = profiles.DropDownItems.Add("Skipped " + Path.GetFileName(path));
                    invalid.ToolTipText = ex.Message;
                    invalid.Enabled = false;
                }
            }
            profiles.DropDownItems.Add(new ToolStripSeparator());
            profiles.DropDownItems.Add("Rescan profiles", null, delegate {
                BeginInvoke((MethodInvoker)RescanProfiles);
            });
            profiles.DropDownItems.Add("Open XML profile...", null, delegate {
                using (OpenFileDialog dialog = new OpenFileDialog())
                {
                    dialog.Filter = "Decoder profiles (*.xml)|*.xml";
                    if (dialog.ShowDialog(this) == DialogResult.OK) SelectProfile(dialog.FileName);
                }
            });
        }

        void RescanProfiles()
        {
            DiscoverProfiles();
            List<string> failed = new List<string>();
            foreach (Capture source in sources.Items)
            {
                if (source.ProfilePath == null) continue;
                try { source.Profile = new Profile(source.ProfilePath); }
                catch (Exception ex)
                {
                    failed.Add(source.Name + " — " + ex.Message);
                    source.Profile = null;
                    source.ProfilePath = null;
                }
            }
            refresh();
            if (failed.Count > 0) MessageBox.Show(this, String.Join(Environment.NewLine, failed.ToArray()),
                "Reverted to generic decoding");
        }

        void SelectProfile(string path)
        {
            if (active == null) return;
            try { active.Profile = path == null ? null : new Profile(path); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not load profile");
                return;
            }
            active.ProfilePath = path;
            refresh();
        }

        void Display(Capture.Frame capture, int number)
        {
            byte[] b = capture.Data;
            int cmd = b[3];
            Packet packet = new Packet(b, active.Family);
            bool network = cmd == 0x2b || (packet.Legacy ? cmd == 2 : cmd == 3);
            bool clock = cmd == 0x1c || (packet.Legacy ? cmd == 6 : cmd == 0x0c);
            if ((checkBoxHIdeHeartbeat.Checked && cmd == 0) ||
                (checkBoxHideWiFiState.Checked && network) ||
                (checkBoxHideDate.Checked && clock)) return;

            Profile selected = active.Blocked ? null : active.Profile;
            string command = packet.Info;
            if (selected != null && packet.Valid && packet.Warning.Length == 0)
            {
                string annotation = selected.Command(b);
                if (annotation.Length > 0) command += " " + annotation;
            }
            string raw = FrameReader.Hex(b, 0, b.Length);
            for (int i = 0; i < Math.Max(1, packet.Points.Count); i++)
            {
                string[] fields = new string[] {
                    capture.Direction, "55 AA", b[2].ToString("X2"), cmd.ToString("X2"),
                    (b.Length-7).ToString("X4"), "", "", "", "", "",
                    b[b.Length-1].ToString("X2"), command, "", number.ToString(), capture.Time,
                    active.Name, ProfileLabel(), packet.Points.Count == 0 ? "" : (i + 1).ToString()
                };
                Color color = Color.Empty;
                if (packet.Points.Count == 0)
                {
                    fields[8] = FrameReader.Hex(b, 6, b.Length-7);
                    fields[9] = packet.Info;
                }
                else
                {
                    Point p = packet.Points[i];
                    fields[5] = p.Id.ToString("X2");
                    fields[6] = p.Type.ToString("X2");
                    fields[7] = p.Data.Length.ToString("X4");
                    fields[8] = p.Hex;
                    TuyaType type = (TuyaType)p.Type;
                    string value = p.Value(checkBoxStrTypeAsBytes.Checked);
                    fields[9] = "dpId=" + p.Id + " " + type + " V=" + value;
                    if (!p.Standard) fields[9] += " (nonstandard)";
                    if (packet.Valid && packet.Warning.Length == 0)
                    {
                        if (p.Standard) tracker.Observe(p, cmd, value, number);
                        if (selected != null) fields[12] = selected.Describe(p);
                        Color preview;
                        if (checkBoxDecodeColors.Checked && p.Type == 3 && p.Data.Length == 12 && parseTuyaColor(p.Text, out preview))
                        {
                            color = preview;
                            fields[9] += " Col: ■";
                        }
                    }
                }
                if (packet.Warning.Length != 0) fields[9] = packet.Warning + " " + fields[9];
                ListViewItem row = new ListViewItem(fields);
                row.Tag = raw;
                row.UseItemStyleForSubItems = false;
                row.SubItems[0].ForeColor = capture.Direction == "OUT" ? Color.Red :
                    capture.Direction == "IN" ? Color.Blue : Color.Gray;
                row.SubItems[2].ForeColor = Color.Magenta;
                row.SubItems[3].ForeColor = Color.Red;
                row.SubItems[4].ForeColor = Color.Green;
                if (!color.IsEmpty) row.SubItems[9].ForeColor = color;
                if (packet.Warning.Length != 0) row.SubItems[9].ForeColor = Color.Firebrick;
                listViewDecoded.Items.Add(row);
            }
        }

        void Render(int start)
        {
            listViewDecoded.BeginUpdate();
            listViewAvailableIDs.BeginUpdate();
            try
            {
                if (start == 0)
                {
                    tracker.Clear();
                    listViewDecoded.Items.Clear();
                }
                rendered = active == null ? 0 : active.Frames.Count;
                for (int i = start; i < rendered; i++) Display(active.Frames[i], i + 1);
                tracker.Display(listViewAvailableIDs, trackerOrder);
            }
            finally
            {
                listViewAvailableIDs.EndUpdate();
                listViewDecoded.EndUpdate();
            }
            if (follow.Checked && listViewDecoded.Items.Count > 0)
                listViewDecoded.EnsureVisible(listViewDecoded.Items.Count - 1);
            UpdateStatus();
        }

        void refresh() { Render(0); }

        Capture NewCapture(string name)
        {
            return new Capture((++nextSource) + " · " + name);
        }

        public void LoadFileBinary(string fname)
        {
            ImportBinary(fname, File.ReadAllBytes(fname));
        }

        void ImportBinary(string fname, byte[] bytes)
        {
            Capture source = NewCapture(Path.GetFileName(fname));
            for (int i = 0; i < bytes.Length; i += 32)
                source.Raw.AppendLine(FrameReader.Hex(bytes, i, Math.Min(32, bytes.Length - i)));
            source.Feed(bytes, "?", "", true);
            sources.SelectedIndex = sources.Items.Add(source);
        }

        void ImportText(string text, string origin)
        {
            Capture source = NewCapture(origin);
            source.ReadText(text);
            sources.SelectedIndex = sources.Items.Add(source);
        }

        private void LoadFileText(string fname) { ImportText(File.ReadAllText(fname), Path.GetFileName(fname)); }

        string findSamplesPath()
        {
            string[] paths = new string[]
            {
                Path.Combine(Application.StartupPath, "samples"),
                "./samples",
                "../samples",
                "../../samples",
            };
            foreach(string s in paths)
            {
                if (Directory.Exists(s))
                    return s;
            }
            return "";
        }
        string formatByteSize(double len)
        {
            string[] sizes = { "B", "KB", "MB", "GB", "TB" };
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len = len / 1024;
            }
            // Adjust the format string to your preferences. For example "{0:0.#}{1}" would
            // show a single decimal place, and no space.
            string result = String.Format("{0:0.##} {1}", len, sizes[order]);
            return result;
        }
        string formatByteSize(string fname)
        {
            long filelen = new FileInfo(fname).Length;
            return formatByteSize(filelen);
        }
        void scanForExamplesCaptures()
        {
            try
            {
                string samplesDir = findSamplesPath();
                if (samplesDir.Length == 0) { examplesToolStripMenuItem.Enabled = false; return; }
                string[] samples = Directory.GetFiles(samplesDir);
                for (int i = 0; i < samples.Length; i++)
                {
                    string path = samples[i];
                    string lenStr = formatByteSize(path);
                    var item2 = new System.Windows.Forms.ToolStripMenuItem()
                    {
                        Name = "Test",
                        Text = Path.GetFileName(path).Replace("&", "&&") + "    " + lenStr,
                        Tag = path
                    };
                    item2.Click += exampleClickListener;
                    examplesToolStripMenuItem.DropDownItems.Add(item2);
                }
            }
            catch(Exception)
            {
                examplesToolStripMenuItem.Enabled = false;
            }
        }
        bool parseTuyaColor(string s, out Color c)
        {
            c = Color.Empty;
            try
            {
                if (s.Length == 12)
                {
                    string[] substrings = new string[3];
                    for (int i = 0; i < 3; i++)
                    {
                        substrings[i] = s.Substring(i * 4, 4);
                    }
                    int hue = int.Parse(substrings[0], System.Globalization.NumberStyles.HexNumber);
                    int sat1000 = int.Parse(substrings[1], System.Globalization.NumberStyles.HexNumber);
                    int val1000 = int.Parse(substrings[2], System.Globalization.NumberStyles.HexNumber);
                    if (hue > 360 || sat1000 > 1000 || val1000 > 1000) return false;
                    c = HsvToRgb(hue, sat1000 * 0.001, val1000 * 0.001);
                    return true;
                }
            }
            catch(Exception)
            {
                // TODO: show
            }
            c = Color.Black;
            return false;
        }
        public static Color HsvToRgb(double hue, double saturation, double value)
        {
            int hi = Convert.ToInt32(Math.Floor(hue / 60)) % 6;
            double f = hue / 60 - Math.Floor(hue / 60);

            value = value * 255;
            int v = Convert.ToInt32(value);
            int p = Convert.ToInt32(value * (1 - saturation));
            int q = Convert.ToInt32(value * (1 - f * saturation));
            int t = Convert.ToInt32(value * (1 - (1 - f) * saturation));

            if (hi == 0)
                return Color.FromArgb(255, v, t, p);
            else if (hi == 1)
                return Color.FromArgb(255, q, v, p);
            else if (hi == 2)
                return Color.FromArgb(255, p, v, t);
            else if (hi == 3)
                return Color.FromArgb(255, p, q, v);
            else if (hi == 4)
                return Color.FromArgb(255, t, p, v);
            else
                return Color.FromArgb(255, v, p, q);
        }
        // Method to export ListView data to CSV format
        private string ExportListViewToCsv(System.Windows.Forms.ListView listView)
        {
            StringBuilder csvBuilder = new StringBuilder();

            // Export header (column names)
            for (int col = 0; col < listView.Columns.Count; col++)
            {
                csvBuilder.Append(EscapeCsvValue(listView.Columns[col].Text));
                if (col < listView.Columns.Count - 1)
                {
                    csvBuilder.Append(",");  // Add comma between columns
                }
            }
            csvBuilder.AppendLine();  // New line after header

            // Export rows
            foreach (ListViewItem item in listView.Items)
            {
                // Add the first column value
                csvBuilder.Append(EscapeCsvValue(item.Text));
                for (int subItem = 1; subItem < item.SubItems.Count; subItem++)
                {
                    csvBuilder.Append(",");
                    csvBuilder.Append(EscapeCsvValue(item.SubItems[subItem].Text));
                }
                csvBuilder.AppendLine();  // New line after each row
            }

            return csvBuilder.ToString();
        }

        // Method to escape CSV values (in case they contain commas, quotes, etc.)
        private string EscapeCsvValue(string value)
        {
            if (value.Contains(",") || value.Contains("\"") || value.Contains("\n") || value.Contains("\r"))
            {
                return $"\"{value.Replace("\"", "\"\"")}\"";  // Escape quotes by doubling them
            }
            return value;
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            comboBoxBaud.SelectedIndex = 0;
            scanForExamplesCaptures();
            setDualCaptureEnabled(false);
            refresh();
        }
        private void LoadFile(string fname)
        {
            // Several bundled .txt recordings contain literal 55 AA bytes,
            // sometimes after an ASCII timestamp. These are not UTF-8 text.
            byte[] data = File.ReadAllBytes(fname);
            for (int i = 1; i < data.Length; i++)
                if (data[i-1] == 0x55 && data[i] == 0xaa) { ImportBinary(fname, data); return; }
            if (String.Equals(Path.GetExtension(fname), ".bin", StringComparison.OrdinalIgnoreCase))
                ImportBinary(fname, data);
            else using (StreamReader reader = new StreamReader(new MemoryStream(data), true))
                ImportText(reader.ReadToEnd(), Path.GetFileName(fname));
        }

        void OpenCapture(string path, MethodInvoker load)
        {
            try { load(); }
            catch (IOException ex) { MessageBox.Show(this, ex.Message, Path.GetFileName(path)); }
            catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, Path.GetFileName(path)); }
        }

        private void exampleClickListener(object sender, EventArgs e)
        {
            ToolStripMenuItem it = (ToolStripMenuItem)sender;
            string path = it.Tag as string;
            OpenCapture(path, delegate { LoadFile(path); });
        }

        bool refreshingComparer;
        bool isTheSame(string [] lines, int ofs)
        {
            if (lines[0].Length - 2 < ofs)
            {
                return false;
            }
            string baseText = lines[0].Substring(ofs, 2);
            for (int i = 1; i < lines.Length; i++)
            {
                if(lines[i].Length - 2 < ofs)
                {
                    return false;
                }
                if (lines[i].Substring(ofs, 2).CompareTo(baseText) != 0)
                    return false;
            }
            return true;
        }
        private void richTextBoxComparer_TextChanged(object sender, EventArgs e)
        {
            if (refreshingComparer)
                return;
            refreshingComparer = true;
            string text = richTextBoxComparer.Text;
            int at = richTextBoxComparer.SelectionStart;
            richTextBoxComparer.Text = "";
            string[] lines = text.Split(new char[] { '\n', '\r' },StringSplitOptions.RemoveEmptyEntries);
            for(int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int j = 0;
                while(j < line.Length)
                {
                    if(line[j] == ' ')
                    {
                        RichTextBoxExtensions.AppendText(richTextBoxComparer," ", Color.White);
                        j++;
                        continue;
                    }
                    bool same = isTheSame(lines, j);
                    Color c;
                    if (same) {
                        c = Color.Green;
                    }
                    else
                    {
                        c = Color.Red;
                    }
                    int max = line.Length - j;
                    if (max > 2)
                        max = 2;
                    RichTextBoxExtensions.AppendText(richTextBoxComparer,line.Substring(j,max), c);
                    j += 2;
                }
                RichTextBoxExtensions.AppendText(richTextBoxComparer,Environment.NewLine);
            }
            richTextBoxComparer.SelectionStart = at;
            refreshingComparer = false;
        }

        private void ourForumToolStripMenuItem_Click(object sender, EventArgs e)
        {
            System.Diagnostics.Process.Start("http://elektroda.com");
        }

        private void ourTutorialsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            System.Diagnostics.Process.Start("https://www.elektroda.com/rtvforum/forum517.html");
        }

        private void openToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "Binary files (*.bin)|*.bin|All files (*.*)|*.*";
            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                string fileName = openFileDialog.FileName;
                OpenCapture(fileName, delegate { LoadFileBinary(fileName); });
            }
        }

        private void openTextToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                string fileName = openFileDialog.FileName;
                OpenCapture(fileName, delegate { LoadFileText(fileName); });
            }
        }

        public void setDualCaptureEnabled(bool b)
        {
            comboBoxPortRX.Enabled = b;
            comboBoxPortTX.Enabled = b;
            comboBoxBaud.Enabled = b;
            buttonOpenCloseRX.Enabled = b;
            buttonOpenCloseTX.Enabled = b;
            checkBoxPauseUART.Enabled = b;
            if (checkBoxRealtimeDual.Checked != b)
            {
                checkBoxRealtimeDual.Checked = b;
            }
            if (b && portRX == null)
            {
                portRX = new SinglePort(buttonOpenCloseRX, comboBoxPortRX, labelRXStats,
                    delegate(byte[] data, DateTime time) { Receive(data, "IN", time); }, comboBoxBaud);
                portTX = new SinglePort(buttonOpenCloseTX, comboBoxPortTX, labelTXStats,
                    delegate(byte[] data, DateTime time) { Receive(data, "OUT", time); }, comboBoxBaud);
                portRX.SessionEnded += EndSession;
                portTX.SessionEnded += EndSession;
            }
        }

        void Receive(byte[] data, string direction, DateTime received)
        {
            if (checkBoxPauseUART.Checked) return;
            if (live == null)
            {
                live = NewCapture("UART " + DateTime.Now.ToString("HH:mm:ss"));
                sources.SelectedIndex = sources.Items.Add(live);
            }
            string time = received.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
            live.Raw.Append(direction == "IN" ? "//R " : "//S ").AppendLine(time)
                .AppendLine(FrameReader.Hex(data, 0, data.Length));
            if (live.Feed(data, direction, time, false) && live.Profile != null) redraw = true;
            if (!batching) ShowLive();
        }

        void ShowLive()
        {
            if (live == null || live != active) return;
            if (rawLength != live.Raw.Length)
            {
                richTextBoxSrc.AppendText(live.Raw.ToString(rawLength, live.Raw.Length - rawLength));
                rawLength = live.Raw.Length;
                if (follow.Checked) richTextBoxSrc.ScrollToCaret();
                UpdateStatus();
            }
            if (redraw || rendered != live.Frames.Count) Render(redraw ? 0 : rendered);
            redraw = false;
        }

        public void addPacketRX(byte[] data) { Receive(data, "IN", DateTime.Now); }
        public void addPacketTX(byte[] data) { Receive(data, "OUT", DateTime.Now); }

        void EndSession(object sender, EventArgs e)
        {
            if (sender is SinglePort) allPorts = null;
            if (live == null) return;
            live.Finish();
            ShowLive();
            live = null;
            UpdateStatus();
        }

        void PauseChanged(object sender, EventArgs e)
        {
            if (portRX == null) return;
            portRX.Paused = portTX.Paused = checkBoxPauseUART.Checked;
            if (checkBoxPauseUART.Checked) EndSession(sender, e);
        }

        private void checkBoxRealtimeDual_CheckedChanged(object sender, EventArgs e)
        {
            setDualCaptureEnabled(checkBoxRealtimeDual.Checked);
            if (!checkBoxRealtimeDual.Checked)
            {
                portRX.closePort();
                portTX.closePort();
                checkBoxPauseUART.Checked = false;
                EndSession(sender, e);
            }
        }

        string[] allPorts;

        void setPorts(string[] newPorts)
        {
            if (allPorts != null && allPorts.Length == newPorts.Length &&
                Array.TrueForAll(newPorts, delegate(string name) { return Array.IndexOf(allPorts, name) >= 0; }))
                return;
            allPorts = newPorts;
            if (portRX == null || !portRX.IsOpen) updateComboBox(comboBoxPortRX);
            if (portTX == null || !portTX.IsOpen) updateComboBox(comboBoxPortTX);
        }

        void updateComboBox(ComboBox ports)
        {
            string previous = ports.SelectedItem as string;
            ports.Items.Clear();
            ports.Items.AddRange(allPorts);
            int index = Array.IndexOf(allPorts, previous);
            ports.SelectedIndex = index >= 0 ? index : allPorts.Length - 1;
        }

        void scanForCOMPorts()
        {
            string[] newPorts = SerialPort.GetPortNames();
            setPorts(newPorts);
        }

        private void comboBoxBaud_SelectedIndexChanged(object sender, EventArgs e)
        {

        }

        private void buttonClear_Click(object sender, EventArgs e)
        {
            if (portRX != null) { portRX.ClearPending(); portTX.ClearPending(); }
            live = active = null;
            sources.Items.Clear();
            rawLength = nextSource = 0;
            redraw = false;
            richTextBoxSrc.Clear();
            textBox_decode.Clear();
            refresh();
        }

        private void checkBoxStrTypeAsBytes_CheckedChanged(object sender, EventArgs e)
        {
            refresh();
        }

        private void checkBoxHIdeHeartbeat_CheckedChanged(object sender, EventArgs e)
        {
            refresh();
        }

        private void checkBoxDecodeColors_CheckedChanged(object sender, EventArgs e)
        {
            refresh();
        }

        private void checkBoxHideWiFiState_CheckedChanged(object sender, EventArgs e)
        {
            refresh();
        }

        private void buttonCopyDecodedToClipboard_Click(object sender, EventArgs e)
        {
            string csv = ExportListViewToCsv(listViewDecoded);

            // Copy the CSV to the clipboard
            Clipboard.SetText(csv);

            MessageBox.Show("Data copied to clipboard.");
        }

        private void buttonCopyRawToClipboard_Click(object sender, EventArgs e)
        {
            try 
            { 
                if (active == null || active.Raw.Length == 0) return;
                Clipboard.SetText(active.Raw.ToString());
                MessageBox.Show("Data copied to clipboard.");
            }
            catch(Exception)
            {
                MessageBox.Show("No data available");
            }
        }

        private void checkBoxHideDate_CheckedChanged(object sender, EventArgs e)
        {
            refresh();
        }

        private void label3_Click(object sender, EventArgs e)
        {

        }

        private void cb_decode_Click(object sender, EventArgs e)
        {
            if (textBox_decode.TextLength != 0) ImportText(textBox_decode.Text, "Paste");
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            if (scanTicks++ % 40 == 0) scanForCOMPorts();
            if (portRX == null || !checkBoxRealtimeDual.Checked) return;
            batching = true;
            try
            {
                portRX.runFrame();
                portTX.runFrame();
            }
            finally { batching = false; }
            ShowLive();
            comboBoxBaud.Enabled = !portRX.IsOpen && !portTX.IsOpen;
        }
    }
}

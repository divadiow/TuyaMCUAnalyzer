using System;
using System.CodeDom;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;


namespace TuyaMCUAnalyzer
{
    public partial class FormTuyaMCUAnalyzer : Form
    {
        Dictionary<int, IDTracker> vars = new Dictionary<int, IDTracker>();
        IDsTracker tracker;
        SinglePort portRX, portTX;

        public FormTuyaMCUAnalyzer()
        {
            InitializeComponent();
            ConfigureDecoder();
        }
        sealed class CapturedFrame
        {
            public byte[] Frame;
            public string Direction;
            public ProductReport Product;
        }

        readonly List<CapturedFrame> captures = new List<CapturedFrame>();
        Profile profile;
        Family family;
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
                    default: result = a.id.CompareTo(b.id); break;
                }
                if (result == 0) result = a.id.CompareTo(b.id);
                return Direction * result;
            }
        }

        void UpdateTrackerHeaders()
        {
            string[] names = { "ID", "Type", "VCnt", "Values" };
            names[trackerOrder.Column] += trackerOrder.Direction == 1 ? " ▲" : " ▼";
            for (int i = 0; i < names.Length; i++) listViewAvailableIDs.Columns[i].Text = names[i];
        }

        void ConfigureDecoder()
        {
            tracker = new IDsTracker();
            CHDecoded.Width = 270;
            CHData.Width = 155;
            listViewDecoded.Columns.Add("Command", 175);
            listViewDecoded.Columns.Add("Profile", 260);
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
            int[] widths = { 44, 74, 60, 138 };
            for (int i = 0; i < widths.Length; i++) listViewAvailableIDs.Columns[i].Width = widths[i];
            UpdateTrackerHeaders();
            listViewAvailableIDs.ColumnClick += delegate(object sender, ColumnClickEventArgs e) {
                trackerOrder.Direction = e.Column == trackerOrder.Column ? -trackerOrder.Direction : 1;
                trackerOrder.Column = e.Column;
                UpdateTrackerHeaders();
                listViewAvailableIDs.BeginUpdate();
                try { tracker.display(listViewAvailableIDs, vars, trackerOrder); }
                finally { listViewAvailableIDs.EndUpdate(); }
            };
            menuStrip1.Items.Add(protocol);
            foreach (Family mode in Enum.GetValues(typeof(Family)))
            {
                Family choice = mode;
                protocol.DropDownItems.Add(choice.ToString(), null, delegate {
                    family = choice;
                    protocol.Text = "Protocol: " + family;
                    refresh();
                });
            }
            menuStrip1.Items.Add(profiles);
            DiscoverProfiles();
            FormClosed += delegate {
                if (portRX != null) portRX.closePort();
                if (portTX != null) portTX.closePort();
            };
        }

        readonly List<Profile> discovered = new List<Profile>();
        bool matchProduct;
        ProductReport live = new ProductReport();

        void DiscoverProfiles()
        {
            profiles.DropDownItems.Clear();
            discovered.Clear();
            profiles.DropDownItems.Add("Generic", null, delegate { SelectProfile(null); });
            profiles.DropDownItems.Add("Match product and firmware", null, delegate {
                profile = null;
                matchProduct = true;
                profiles.Text = "Profile: match PID";
                refresh();
            });
            profiles.DropDownItems.Add(new ToolStripSeparator());
            string folder = Path.Combine(Application.StartupPath, "profiles");
            List<string> files = new List<string>();
            string rgb = Path.Combine(Application.StartupPath, "DP-Light.xml");
            if (File.Exists(rgb)) files.Add(rgb);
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
                    discovered.Add(candidate);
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
                BeginInvoke((MethodInvoker)delegate { DiscoverProfiles(); refresh(); });
            });
            profiles.DropDownItems.Add("Open XML profile...", null, delegate {
                using (OpenFileDialog dialog = new OpenFileDialog())
                {
                    dialog.Filter = "Decoder profiles (*.xml)|*.xml";
                    if (dialog.ShowDialog(this) == DialogResult.OK) SelectProfile(dialog.FileName);
                }
            });
        }

        void SelectProfile(string path)
        {
            try { profile = path == null ? null : new Profile(path); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not load profile");
                return;
            }
            matchProduct = false;
            profiles.Text = "Profile: " + (profile == null ? "generic" : profile.Name);
            refresh();
        }

        void Display(CapturedFrame capture)
        {
            byte[] b = capture.Frame;
            int cmd = b[3];
            Packet packet = new Packet(b, family);
            if ((checkBoxHIdeHeartbeat.Checked && cmd == 0) ||
                (checkBoxHideWiFiState.Checked && (packet.Legacy ? cmd == 2 : cmd == 3)) ||
                (checkBoxHideDate.Checked && (cmd == 0x1c || (packet.Legacy && cmd == 6)))) return;

            Profile selected = matchProduct ? capture.Product.Match(discovered) : profile;
            bool mismatch = selected != null && selected.Identity != null &&
                (capture.Product.Conflict || (capture.Product.Identity != null &&
                 capture.Product.Identity != selected.Identity));
            if (mismatch) selected = null;
            string command = packet.Info;
            if (selected != null && packet.Valid) command += " " + selected.Command(b);
            string raw = FrameReader.Hex(b, 0, b.Length);
            for (int i = 0; i < Math.Max(1, packet.Points.Count); i++)
            {
                string[] fields = new string[] {
                    capture.Direction, "55 AA", b[2].ToString("X2"), cmd.ToString("X2"),
                    (b.Length-7).ToString("X4"), "", "", "", "", "",
                    b[b.Length-1].ToString("X2"), command, ""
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
                        if (p.Numeric) tracker.addValueInt(p.Id, type, p.Number, vars);
                        else tracker.addValueStr(p.Id, type, value, vars);
                        if (selected != null) fields[12] = selected.Describe(p);
                        if (matchProduct && fields[12].Length != 0)
                            fields[12] = selected.Name + " / " + fields[12];
                        Color preview;
                        if (checkBoxDecodeColors.Checked && p.Data.Length == 12 && parseTuyaColor(p.Text, out preview))
                        {
                            color = preview;
                            fields[9] += " Col: ■";
                        }
                    }
                }
                if (packet.Warning.Length != 0) fields[9] = packet.Warning + " " + fields[9];
                if (mismatch) fields[12] = "Product mismatch";
                if (matchProduct && cmd == 1 && packet.Valid && b.Length > 7)
                    fields[12] = selected == null ? "No unique match" : selected.Name;
                ListViewItem row = new ListViewItem(fields);
                row.Tag = raw;
                row.UseItemStyleForSubItems = false;
                row.SubItems[0].ForeColor = capture.Direction == "OUT" ? Color.Red : Color.Blue;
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
                    vars.Clear();
                    listViewDecoded.Items.Clear();
                }
                for (int i = start; i < captures.Count; i++) Display(captures[i]);
                tracker.display(listViewAvailableIDs, vars, trackerOrder);
            }
            finally
            {
                listViewAvailableIDs.EndUpdate();
                listViewDecoded.EndUpdate();
            }
            if (listViewDecoded.Items.Count > 0) listViewDecoded.EnsureVisible(listViewDecoded.Items.Count-1);
        }

        void refresh() { Render(0); }

        bool Remember(byte[] frame, string direction, ProductReport product)
        {
            captures.Add(new CapturedFrame { Frame = frame, Direction = direction, Product = product });
            return product.Observe(frame);
        }

        void Import(byte[] bytes, string direction, string origin, ProductReport product)
        {
            FrameReader reader = new FrameReader();
            foreach (byte[] b in reader.Feed(bytes, bytes.Length, true))
            {
                Remember(b, direction, product);
                richTextBoxSrc.AppendText("//" + (direction == "OUT" ? "S" : "R") + " by " + origin +
                    Environment.NewLine + FrameReader.Hex(b, 0, b.Length) + Environment.NewLine);
            }
        }

        public void LoadFileBinary(string fname)
        {
            int start = captures.Count;
            Import(File.ReadAllBytes(fname), "IN", "File", new ProductReport());
            Render(start);
        }

        void ImportText(string text, string origin)
        {
            int start = captures.Count;
            ProductReport product = new ProductReport();
            string direction = "IN";
            StringBuilder hex = new StringBuilder();
            using (StringReader lines = new StringReader(text))
            {
                string line;
                while ((line = lines.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.StartsWith("//R") || line.StartsWith("//S"))
                    {
                        Import(FrameReader.ParseHex(hex.ToString()), direction, origin, product);
                        hex.Length = 0;
                        direction = line[2] == 'S' ? "OUT" : "IN";
                    }
                    int comment = line.IndexOf("//", StringComparison.Ordinal);
                    if (comment >= 0) line = line.Substring(0, comment);
                    hex.AppendLine(line);
                }
            }
            Import(FrameReader.ParseHex(hex.ToString()), direction, origin, product);
            Render(start);
        }

        private void LoadFileText(string fname) { ImportText(File.ReadAllText(fname), "File"); }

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
                        Text = path + "    " + lenStr,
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
            if (value.Contains(",") || value.Contains("\"") || value.Contains("\n"))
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
            string ext = Path.GetExtension(fname);
            if (String.Equals(ext, ".bin", StringComparison.OrdinalIgnoreCase))
            {
                LoadFileBinary(fname);
            }
            else
            {
                LoadFileText(fname);
            }
        }
        private void exampleClickListener(object sender, EventArgs e)
        {
            ToolStripMenuItem it = (ToolStripMenuItem)sender;
            string path = it.Tag as string;
            LoadFile(path);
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
                LoadFileBinary(fileName);
            }
        }

        private void openTextToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                string fileName = openFileDialog.FileName;
                LoadFileText(fileName);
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
                portRX = new SinglePort(buttonOpenCloseRX, comboBoxPortRX, labelRXStats, addPacketRX, comboBoxBaud);         
                portTX = new SinglePort(buttonOpenCloseTX, comboBoxPortTX, labelTXStats, addPacketTX, comboBoxBaud);
            }
        }
        public void addPacket(byte [] data, string comment, string marker, Color c)
        {
            if (checkBoxPauseUART.Checked)
            {
                // ignore
                return;
            }
            string s = FrameReader.Hex(data, 0, data.Length);
            bool changed = Remember(data, marker == "R" ? "IN" : "OUT", live);
            Render(changed && (matchProduct || profile != null) ? 0 : captures.Count - 1);
            string final = "//"+marker+" " + DateTime.Now + " " + comment + Environment.NewLine
                + s + Environment.NewLine;
            RichTextBoxExtensions.AppendText(richTextBoxSrc, final, c);
            // autoscroll to last line
            richTextBoxSrc.SelectionStart = richTextBoxSrc.Text.Length;
            richTextBoxSrc.ScrollToCaret();
        }
        // called from SinglePort
        public void addPacketRX(byte [] data)
        {
            addPacket(data, "WiFi received:", "R", Color.Blue);
        }
        // called from SinglePort
        public void addPacketTX(byte[] data)
        {
            addPacket(data, "WiFi sent:", "S", Color.Red);
        }
        private void checkBoxRealtimeDual_CheckedChanged(object sender, EventArgs e)
        {
            setDualCaptureEnabled(checkBoxRealtimeDual.Checked);
            if (!checkBoxRealtimeDual.Checked)
            {
                portRX.closePort();
                portTX.closePort();
                live = new ProductReport();
            }
        }

        string[] allPorts;

        void setPorts(string[] newPorts)
        {
            if (allPorts != null)
            {
                if (allPorts.Length == newPorts.Length)
                {
                    bool bChange = false;
                    for (int i = 0; i < allPorts.Length; i++)
                    {
                        if (allPorts[i] != newPorts[i])
                        {
                            bChange = true;
                            break;
                        }
                    }
                    if (bChange == false)
                    {
                        return;
                    }
                }
            }
            allPorts = newPorts;
            updateComboBox(comboBoxPortRX);
            updateComboBox(comboBoxPortTX);
        }
        public void updateComboBox( System.Windows.Forms.ComboBox comboBoxUART) { 
            string prevPort = "";
            if (comboBoxUART.SelectedIndex != -1)
            {
                prevPort = comboBoxUART.SelectedItem.ToString();
            }
            comboBoxUART.Items.Clear();
            int newIndex = allPorts.Length - 1;
            for (int i = 0; i < allPorts.Length; i++)
            {
                if (prevPort == allPorts[i])
                    newIndex = i;
                comboBoxUART.Items.Add(allPorts[i]);
            }
            if (newIndex != -1)
            {
                comboBoxUART.SelectedIndex = newIndex;
            }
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
            captures.Clear();
            live = new ProductReport();
            listViewAvailableIDs.Items.Clear();
            richTextBoxSrc.Text = "";
            if (portRX != null) { portRX.ClearPending(); portTX.ClearPending(); }
            textBox_decode.Text = "";
            listViewDecoded.Items.Clear();
            if (checkBoxRealtimeDual.Checked)
            {
                portRX.totalBytesReceived = 0;
                portTX.totalBytesReceived = 0;
            }
            vars.Clear();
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
                Clipboard.SetText(richTextBoxSrc.Text);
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
            string entry = textBox_decode.Text.ToUpper();
            ImportText(entry, "Decode entry");
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            scanForCOMPorts();
           
            if (portRX != null)
            {
                portRX.runFrame();
            }
            if (portTX != null)
            {
                portTX.runFrame();
            }
        }
    }
}


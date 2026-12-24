using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using TuyaMCUAnalyzer;

class FormsTests
{
    const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
    static FormTuyaMCUAnalyzer form;
    static object Get(string name) { return form.GetType().GetField(name, flags).GetValue(form); }
    static object Call(string name, params object[] values)
    {
        return form.GetType().GetMethod(name, flags).Invoke(form, values);
    }
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }

    static byte[] Hex(string text)
    {
        byte[] bytes = new byte[text.Length / 2];
        for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
        return bytes;
    }

    static void Report(int id, int type, string hex, bool tx)
    {
        byte[] frame = Hex("55AA03070000" + id.ToString("X2") + type.ToString("X2") + "0000" + hex + "00");
        frame[5] = (byte)(frame.Length - 7);
        frame[9] = (byte)(frame.Length - 11);
        int sum = 0;
        foreach (byte b in frame) sum += b;
        frame[frame.Length - 1] = (byte)(sum & 255);
        if (tx) form.addPacketTX(frame); else form.addPacketRX(frame);
    }

    static void Click(ListView ids, int column)
    {
        typeof(ListView).GetMethod("OnColumnClick", flags).Invoke(ids, new object[] {new ColumnClickEventArgs(column)});
        Application.DoEvents();
    }

    static void Expect(ListView ids, string expected, string label)
    {
        string[] actual = new string[ids.Items.Count];
        for (int i = 0; i < actual.Length; i++) actual[i] = ids.Items[i].Text;
        string result = String.Join(",", actual);
        Check(result == expected, label + " expected " + expected + " got " + result);
    }

    static void TestSorting(ListView ids)
    {
        Check(ids.HeaderStyle == ColumnHeaderStyle.Clickable, "clickable headers");
        Call("buttonClear_Click", null, EventArgs.Empty);
        ((CheckBox)Get("checkBoxStrTypeAsBytes")).Checked = false;
        Report(31, 4, "02", false);
        Report(2, 2, "0000000A", false);
        Report(10, 1, "01", false);
        Expect(ids, "2,10,31", "ID ascending");
        Click(ids, 0);
        Expect(ids, "31,10,2", "ID descending");
        Report(7, 3, "31352C203230", true);
        Expect(ids, "31,10,7,2", "ID descending after TX");
        Click(ids, 0);
        Report(40, 0, "ABCD", false);
        Expect(ids, "2,7,10,31,40", "ID ascending after RX");
        Click(ids, 1);
        Expect(ids, "10,31,40,7,2", "Type ascending");
        Report(33, 5, "01", false);
        Expect(ids, "33,10,31,40,7,2", "Type ascending after RX");
        Click(ids, 1);
        Report(6, 2, "FFFFFFFA", true);
        Expect(ids, "6,2,7,40,31,10,33", "Type descending after TX");
        Call("buttonClear_Click", null, EventArgs.Empty);
        Report(10, 1, "01", false);
        Report(2, 2, "0000000A", false);
        Report(2, 2, "00000001", false);
        for (int i = 0; i < 10; i++) Report(31, 4, i.ToString("X2"), true);
        Click(ids, 2);
        Expect(ids, "10,2,31", "VCnt ascending numeric");
        Report(10, 1, "00", true);
        Expect(ids, "2,10,31", "VCnt ascending tie by ID");
        Click(ids, 2);
        Expect(ids, "31,10,2", "VCnt descending");
        Report(2, 2, "00000003", false);
        Expect(ids, "31,2,10", "VCnt descending after RX");
        Call("buttonClear_Click", null, EventArgs.Empty);
        Report(2, 2, "0000000A", false);
        Report(31, 4, "02", true);
        Report(7, 3, "31352C203230", false);
        Click(ids, 3);
        Expect(ids, "31,2,7", "Values ascending numeric before text");
        Report(6, 2, "FFFFFFFA", true);
        Expect(ids, "6,31,2,7", "Values ascending signed after TX");
        Click(ids, 3);
        Expect(ids, "7,2,31,6", "Values descending");
        Report(40, 0, "ABCD", false);
        Expect(ids, "7,40,2,31,6", "Values descending after RX");
        for (int i = 0; i < 4; i++) Report(2, 2, i.ToString("X8"), false);
        Expect(ids, "7,40,31,2,6", "Values after transition to min/max");
        Call("refresh");
        Expect(ids, "7,40,31,2,6", "retained after full replay");
    }

    static void Menu(string text)
    {
        foreach (ToolStripItem item in ((ToolStripMenuItem)Get("profiles")).DropDownItems)
            if (item.Text == text && item.Enabled)
            {
                item.PerformClick();
                Application.DoEvents();
                return;
            }
        throw new Exception("Missing menu item " + text);
    }

    static int Labels(ListView rows, string prefix)
    {
        int count = 0;
        foreach (ListViewItem row in rows.Items)
            if (row.SubItems[12].Text.StartsWith(prefix)) count++;
        return count;
    }

    static void TestProfiles(ListView rows)
    {
        Call("buttonClear_Click", null, EventArgs.Empty);
        ToolStripComboBox sources = (ToolStripComboBox)Get("sources");
        Call("LoadFile", "project/samples/PJ-MGW1103_clamp_bulb_20W-0.083A-240V_tx.bin");
        Check(Labels(rows, "Current") == 0, "generic even with known product");
        Menu("PJ-MGW1103 clamp");
        Check(Labels(rows, "Current value=0.084 A") > 0, "manual clamp");
        Call("LoadFile", "project/samples/on_esp_rx_centerButton.txt");
        Check(Labels(rows, "Brightness") == 0 && rows.Items.Count == 57, "new file starts generic");
        Menu("Neo NAS-DM01W");
        Check(Labels(rows, "Brightness value=10 %") > 0, "manual dimmer");
        Menu("Rescan profiles");
        Check(Labels(rows, "Brightness value=10 %") > 0, "rescan replay");
        Call("LoadFile", "project/samples/th06_capt_on_wb3s_rxd1_powerOn_hex.txt");
        ListView ids = (ListView)Get("listViewAvailableIDs");
        foreach (ListViewItem item in ids.Items)
            if (item.Text == "1") Check(item.SubItems[1].Text == "Val" &&
                !item.SubItems[3].Text.Contains("1, 0"), "tracker belongs to TH06 only");
        Menu("Neo NAS-DM01W");
        Check(Labels(rows, "Brightness") == 0 && ((Label)Get("label4")).Text.Contains("blocked"),
            "known contradiction blocks annotation");
        Call("LoadFile", "project/samples/AT4PBW_1.bin");
        Menu("AT4PBW v1.0.5");
        Check(Labels(rows, "DP17 records") == 4 && rows.Items[0].SubItems[16].Text.Contains("unverified"),
            "manual partial capture marked unverified");
        sources.SelectedIndex = 0;
        Check(Labels(rows, "Current value=0.084 A") > 0, "source restores only its own profile");
        Menu("Generic");
        foreach (ListViewItem row in rows.Items)
            if (row.SubItems[12].Text != "") throw new Exception("Residual profile label");

        Call("buttonClear_Click", null, EventArgs.Empty);
        byte[] brightness = Hex("55aa0307000802020004000000647d");
        form.addPacketRX(brightness);
        Menu("Neo NAS-DM01W");
        form.addPacketRX(Hex("55aa0301002a7b2270223a22706b6636676761616f66676f7439626b222c2276223a22312e302e30222c226d223a307d1b"));
        Check(Labels(rows, "Brightness") == 1 && rows.Items[0].SubItems[16].Text.Contains("manual"),
            "late product confirms manual choice");
        form.addPacketRX(Hex("55aa0301002a7b2270223a22646a66657039733673336232716b3839222c2276223a22312e302e30222c226d223a327d63"));
        Check(Labels(rows, "Brightness") == 0 && rows.Items.Count == 3, "conflicting reports retract labels");
    }

    static void TestEvidence(ListView rows, ListView ids)
    {
        Call("buttonClear_Click", null, EventArgs.Empty);
        string damaged = "2255AA0000000755AA00000000FF0055AA03";
        Call("ImportText", damaged, "nested");
        RichTextBox raw = (RichTextBox)Get("richTextBoxSrc");
        Check(rows.Items.Count == 2 && raw.Text == damaged, "raw includes noise and partial tail exactly once");
        Call("ImportText", raw.Text, "reimport");
        Check(rows.Items.Count == 2 && rows.Items[1].Text == "?", "round trip and unknown direction");
        Call("ImportText", "55AA00000000\n12:34:56 FF", "timestamp");
        Check(rows.Items.Count == 1 && rows.Items[0].SubItems[9].Text == "Heartbeat", "timestamp excluded");
        Call("buttonClear_Click", null, EventArgs.Empty);
        form.addPacketRX(Hex("55AA0007FFFF55AA00000000FF"));
        Check(rows.Items.Count == 0, "length can still be a genuine long frame");
        ((ToolStripMenuItem)Get("resync")).PerformClick();
        Check(rows.Items.Count == 1, "manual recovery from false length");
        form.addPacketRX(Hex("55AA03"));
        form.addPacketTX(Hex("55AA00000000FF"));
        form.addPacketRX(Hex("07000802020004000000647D"));
        Check(rows.Items.Count == 3 && rows.Items[2].SubItems[5].Text == "02", "interleaved UART fragments");
        Call("ImportText", raw.Text, "replay");
        Check(rows.Items.Count == 3 && rows.Items[1].Text == "OUT", "replay preserves fragments by direction");
        Call("buttonClear_Click", null, EventArgs.Empty);
        Report(4, 3, "41", false);
        Report(4, 2, "00000009", false);
        Report(4, 1, "02", false);
        Report(4, 2, "00000009", false);
        Report(4, 2, "00000002", false);
        form.addPacketTX(Hex("55AA00060008040200040000000219"));
        Check(ids.Items.Count == 3, "types and writes separated, invalid Bool excluded");
        foreach (ListViewItem item in ids.Items)
            if (item.SubItems[1].Text == "Val" && item.SubItems[6].Text == "Report")
                Check(item.SubItems[4].Text == "2" && item.SubItems[5].Text == "1" &&
                    item.SubItems[7].Text == "3", "latest, changes and observations");
        Check(((string)Call("EscapeCsvValue", "a\rb")) == "\"a\rb\"", "CSV carriage return");
    }

    static void TestExamples(ListView rows)
    {
        int files = 0, total = 0;
        foreach (string line in File.ReadAllLines("tests/Captures.tsv"))
        {
            string[] cells = line.Split('\t');
            if (cells[0] == "Sample") continue;
            Call("buttonClear_Click", null, EventArgs.Empty);
            Call("LoadFile", Path.Combine("project/samples", cells[0]));
            int frames = 0;
            foreach (ListViewItem item in rows.Items)
            {
                if (item.SubItems[9].Text.Contains("Bad checksum")) throw new Exception("Checksum " + cells[0]);
                if (item.SubItems[17].Text == "" || item.SubItems[17].Text == "1") frames++;
            }
            if (frames != int.Parse(cells[4])) throw new Exception(cells[0] + " frames " + frames + " expected " + cells[4]);
            total += frames;
            files++;
        }
        Check(files == 63 && total == 6639, "Examples dispatch for entire corpus");
    }

    static void CheckLayout()
    {
        Size original = form.Size;
        TabControl tabs = (TabControl)Get("tabControl1");
        Control input = (Control)Get("inputRow");
        Control workspace = (Control)Get("workspace");
        Control sidebar = (Control)Get("groupBox1");
        Control editor = (Control)Get("richTextBoxComparer");
        foreach (Size size in new Size[] { form.MinimumSize, new Size(1280, 720), original })
        {
            form.Size = size;
            Application.DoEvents();
            foreach (Control a in input.Controls)
            {
                if (!input.ClientRectangle.Contains(a.Bounds) || a.Width < 1 || a.Height < 1)
                    throw new Exception("Clipped control " + a.Name + " at " + size);
                foreach (Control b in input.Controls)
                    if (a != b && a.Bounds.IntersectsWith(b.Bounds))
                        throw new Exception(a.Name + " overlaps " + b.Name + " at " + size);
            }
            Check(((Control)Get("textBox_decode")).Width >= 75 &&
                ((Control)Get("capturePanel")).Right <= sidebar.Left &&
                sidebar.Right <= workspace.ClientSize.Width &&
                ((Control)Get("listViewAvailableIDs")).Height >= 50, "Decode layout at " + form.Size);
            tabs.SelectedIndex = 1;
            Application.DoEvents();
            Check(editor.Top >= ((Control)Get("label5")).Bottom &&
                editor.Bottom <= tabs.SelectedTab.ClientSize.Height && editor.Height > 100,
                "Compare layout at " + form.Size);
            tabs.SelectedIndex = 0;
            Application.DoEvents();
        }
    }

    [STAThread]
    static void Main()
    {
        using (form = new FormTuyaMCUAnalyzer())
        {
            form.Show();
            Application.DoEvents();
            CheckLayout();
            ListView rows = (ListView)Get("listViewDecoded");
            ListView ids = (ListView)Get("listViewAvailableIDs");
            Call("ImportText", "55 aa 03 07 00 0d 140100010116020004000001f43e", "test");
            Check(rows.Items.Count == 2 && ids.Items.Count == 2, "first packet and both DPs");
            Call("SelectProfile", "project/DP-Light.xml");
            Check(rows.Items.Count == 2 && rows.Items[1].SubItems[12].Text.Contains("50%"), "profile replay");
            Check(((string)Call("ExportListViewToCsv", rows)).Contains("50%"), "CSV includes final row");
            Call("ImportText", "//S test\n55AA00000000FF", "test");
            Check(rows.Items.Count == 1 && rows.Items[0].Text == "OUT", "direction");
            CheckBox hide = (CheckBox)Get("checkBoxHIdeHeartbeat");
            hide.Checked = true;
            Check(rows.Items.Count == 0, "filter");
            hide.Checked = false;
            Check(rows.Items.Count == 1, "restore without duplicates");
            form.setDualCaptureEnabled(true);
            object rx = Get("portRX");
            form.setDualCaptureEnabled(false);
            form.setDualCaptureEnabled(true);
            Check(Object.ReferenceEquals(rx, Get("portRX")), "reuse UART handlers");
            form.setDualCaptureEnabled(false);
            Call("buttonClear_Click", null, EventArgs.Empty);
            Check(ids.Items.Count == 0 && rows.Items.Count == 0, "clear tracker");
            form.addPacketRX(Hex("55AA0307000701030003414243DD"));
            Check(rows.Items.Count == 1 && rows.Items[0].SubItems[9].Text.Contains("ABC"), "UART callback");
            ((CheckBox)Get("checkBoxStrTypeAsBytes")).Checked = true;
            Check(rows.Items.Count == 1 && rows.Items[0].SubItems[9].Text.Contains("414243"), "string replay");
            Call("buttonClear_Click", null, EventArgs.Empty);
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, Hex("55AA00000000FF55AA030700101803000C3030663030306234303365382C"));
                form.LoadFileBinary(path);
                Check(rows.Items.Count == 2 && rows.Items[1].SubItems[9].Text.Contains("Col:"), "binary and HSV preview");
            }
            finally { File.Delete(path); }
            Call("buttonClear_Click", null, EventArgs.Empty);
            for (int i = 0; i < 5; i++)
            {
                byte[] data = Hex("55AA03070008160200040000000A37");
                data[13] += (byte)i;
                data[14] += (byte)i;
                form.addPacketRX(data);
            }
            Check(ids.Items.Count == 1 && ids.Items[0].SubItems[3].Text == "Min=10, max=14", "numeric tracker");
            form.addPacketRX(Hex("55AA03070005010100010100"));
            Check(rows.Items[5].SubItems[9].Text.Contains("Bad checksum") && ids.Items.Count == 1, "bad checksum isolation");
            TestSorting(ids);
            TestProfiles(rows);
            TestEvidence(rows, ids);
            TestExamples(rows);
            form.Close();
        }
    }
}

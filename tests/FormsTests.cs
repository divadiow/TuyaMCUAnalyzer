using System;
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
        Expect(ids, "40,7,2,31,6", "Values descending after RX");
        for (int i = 0; i < 4; i++) Report(2, 2, i.ToString("X8"), false);
        Expect(ids, "40,7,31,2,6", "Values after transition to min/max");
        Call("refresh");
        Expect(ids, "40,7,31,2,6", "retained after full replay");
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
        Check(((System.Collections.ICollection)Get("discovered")).Count == 9, "eight profiles and RGB");
        Menu("Match product and firmware");
        Call("LoadFile", "project/samples/PJ-MGW1103_clamp_bulb_20W-0.083A-240V_tx.bin");
        Call("LoadFile", "project/samples/on_esp_rx_centerButton.txt");
        Call("LoadFile", "project/samples/AT4PBW_1.bin");
        int total = rows.Items.Count;
        Check(Labels(rows, "PJ-MGW1103 clamp / ") == 18 &&
            Labels(rows, "PJ-MGW1103 clamp / Current value=0.084 A") > 0 &&
            Labels(rows, "Neo NAS-DM01W / ") == 50 &&
            Labels(rows, "Neo NAS-DM01W / Brightness value=10 %") > 0 &&
            Labels(rows, "AT4PBW") == 0, "separate product contexts");
        Menu("Rescan profiles");
        Check(Labels(rows, "Neo NAS-DM01W / ") == 50 && total == rows.Items.Count, "rescan replay");
        Menu("AT4PBW v1.0.5");
        Check(Labels(rows, "DP17 records") == 4 && Labels(rows, "Product mismatch") > 0, "manual and mismatch");
        Menu("Generic");
        Check(rows.Items.Count == total, "restore generic");
        foreach (ListViewItem row in rows.Items)
            if (row.SubItems[12].Text != "") throw new Exception("Residual profile label");
        // Captured frames from on_esp_rx_centerButton and PJ-MGW1103 bulb TX.
        Call("buttonClear_Click", null, EventArgs.Empty);
        Menu("Match product and firmware");
        byte[] brightness = Hex("55aa0307000802020004000000647d");
        byte[] identity = Hex("55aa0301002a7b2270223a22706b6636676761616f66676f7439626b222c2276223a22312e302e30222c226d223a307d1b");
        form.addPacketRX(brightness);
        Check(rows.Items[0].SubItems[12].Text == "", "no guess before product report");
        form.addPacketRX(identity);
        form.addPacketRX(brightness);
        Check(Labels(rows, "Neo NAS-DM01W / Brightness value=10 %") == 2, "late identity and next UART report");
        form.addPacketRX(Hex("55aa0301002a7b2270223a22646a66657039733673336232716b3839222c2276223a22312e302e30222c226d223a327d63"));
        Check(Labels(rows, "Neo") == 0 && rows.Items.Count == 4, "mixed stream removes annotations");
    }

    [STAThread]
    static void Main()
    {
        using (form = new FormTuyaMCUAnalyzer())
        {
            form.Show();
            Application.DoEvents();
            ListView rows = (ListView)Get("listViewDecoded");
            ListView ids = (ListView)Get("listViewAvailableIDs");
            Call("ImportText", "55 aa 03 07 00 0d 140100010116020004000001f43e", "test");
            Check(rows.Items.Count == 2 && ids.Items.Count == 2, "first packet and both DPs");
            Call("SelectProfile", "project/DP-Light.xml");
            Check(rows.Items.Count == 2 && rows.Items[1].SubItems[12].Text.Contains("50%"), "profile replay");
            Check(((string)Call("ExportListViewToCsv", rows)).Contains("50%"), "CSV includes final row");
            Call("ImportText", "//S test\n55AA00000000FF", "test");
            Check(rows.Items.Count == 3 && rows.Items[2].Text == "OUT", "direction");
            CheckBox hide = (CheckBox)Get("checkBoxHIdeHeartbeat");
            hide.Checked = true;
            Check(rows.Items.Count == 2, "filter");
            hide.Checked = false;
            Check(rows.Items.Count == 3, "restore without duplicates");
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
            form.Close();
        }
    }
}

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
            form.addPacketRX(FrameReader.ParseHex("55AA0307000701030003414243DD"));
            Check(rows.Items.Count == 1 && rows.Items[0].SubItems[9].Text.Contains("ABC"), "UART callback");
            ((CheckBox)Get("checkBoxStrTypeAsBytes")).Checked = true;
            Check(rows.Items.Count == 1 && rows.Items[0].SubItems[9].Text.Contains("414243"), "string replay");
            form.Close();
        }
    }
}

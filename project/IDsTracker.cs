using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace TuyaMCUAnalyzer
{
    sealed class IDTracker
    {
        public int id, Changes, Reports, LatestFrame;
        public TuyaType type;
        public string Role, Latest, Previous;
        public readonly List<int> intValues = new List<int>();
        readonly Dictionary<string, bool> seen = new Dictionary<string, bool>();
        string lastHex;
        int min, max;
        public int Count { get { return seen.Count; } }
        public bool IsRange { get { return intValues.Count >= 5; } }
        public int First { get { return IsRange ? min : intValues[0]; } }
        public int Last { get { return max; } }
        public string Values { get; private set; }
        public int LatestNumber;

        public void Observe(Point point, string value, int frame)
        {
            string hex = point.Hex;
            if (Reports++ != 0 && hex != lastHex)
            {
                Changes++;
                Previous = Latest;
            }
            lastHex = hex;
            Latest = value;
            LatestFrame = frame;
            if (point.Numeric) LatestNumber = point.Number;
            if (seen.ContainsKey(hex)) return;
            seen.Add(hex, true);
            if (point.Numeric)
            {
                if (Count == 1 || LatestNumber < min) min = LatestNumber;
                if (Count == 1 || LatestNumber > max) max = LatestNumber;
                if (intValues.Count < 5) intValues.Add(LatestNumber);
            }
            if (IsRange) Values = "Min=" + min + ", max=" + max;
            else if (Count <= 4) Values = Count == 1 ? value : Values + ", " + value;
            else if (Count == 5) Values += ", …";
        }
    }

    sealed class IDsTracker
    {
        readonly Dictionary<int, IDTracker> rows = new Dictionary<int, IDTracker>();

        public void Clear() { rows.Clear(); }

        public void Observe(Point point, int command, string value, int frame)
        {
            // A request, a cached command and a reported state are different evidence.
            int role = command == 6 || command == 9 ? 1 : command == 0x10 || command == 0x90 ? 2 : 0;
            int key = (role << 16) | (point.Type << 8) | point.Id;
            IDTracker row;
            if (!rows.TryGetValue(key, out row))
            {
                row = new IDTracker { id = point.Id, type = (TuyaType)point.Type,
                    Role = role == 1 ? "Set" : role == 2 ? "Cache" : "Report" };
                rows.Add(key, row);
            }
            row.Observe(point, value, frame);
        }

        public void Display(ListView view, IComparer<IDTracker> order)
        {
            IDTracker selected = view.SelectedItems.Count == 0 ? null : view.SelectedItems[0].Tag as IDTracker;
            List<IDTracker> sorted = new List<IDTracker>(rows.Values);
            sorted.Sort(order);
            view.Items.Clear();
            foreach (IDTracker tr in sorted)
            {
                ListViewItem item = new ListViewItem(new string[] {
                    tr.id.ToString(), tr.type.ToString(), tr.Count.ToString(), tr.Values,
                    tr.Latest, tr.Changes.ToString(), tr.Role, tr.Reports.ToString()
                });
                item.Tag = tr;
                item.ToolTipText = tr.Role + " · frame " + tr.LatestFrame + " · " +
                    (tr.Previous == null ? "" : tr.Previous + " → ") + tr.Latest;
                view.Items.Add(item);
                if (tr == selected) item.Selected = true;
            }
        }
    }
}

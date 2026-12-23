using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;

namespace TuyaMCUAnalyzer
{
    class IDTracker
    {
        public TuyaType type;
        public int id;
        public List<int> intValues = new List<int>();
        public List<string> strValues = new List<string>();

        public int Count { get { return intValues.Count > 0 ? intValues.Count : strValues.Count; } }
        public bool IsRange { get { return intValues.Count >= 5; } }
        public int First { get; private set; }
        public int Last { get; private set; }
        public string Values { get; private set; }

        // Compute display keys once per refresh, never inside a sort comparison.
        public void Prepare()
        {
            if (IsRange)
            {
                First = ArrayUtils.FindMin(intValues);
                Last = ArrayUtils.FindMax(intValues);
                Values = "Min=" + First + ", max=" + Last;
                return;
            }
            bool numeric = intValues.Count > 0;
            if (numeric) First = intValues[0];
            StringBuilder values = new StringBuilder();
            for (int i = 0; i < Count && (numeric || values.Length < 15); i++)
            {
                if (i != 0) values.Append(", ");
                values.Append(numeric ? intValues[i].ToString() : strValues[i]);
            }
            Values = values.ToString();
        }

        public void addValue(int i)
        {
            if(intValues.IndexOf(i)==-1)
            {
                intValues.Add(i);
            }
        }
        public void addValue(string i)
        {
            if (strValues.IndexOf(i) == -1)
            {
                strValues.Add(i);
            }
        }
    }
    class IDsTracker
    {
        public void addValueInt(int id, TuyaType type, int value, Dictionary<int, IDTracker> vars)
        {
            IDTracker tr;
            vars.TryGetValue(id, out tr);
            if(tr == null)
            {
                tr = new IDTracker();
                tr.id = id;
                tr.type = type;
                vars.Add(id, tr);
            }
            tr.addValue(value);
        }
        public void addValueStr(int id, TuyaType type, string value, Dictionary<int, IDTracker> vars)
        {
            IDTracker tr;
            vars.TryGetValue(id, out tr);
            if (tr == null)
            {
                tr = new IDTracker();
                tr.id = id;
                tr.type = type;
                vars.Add(id, tr);
            }
            tr.addValue(value);
        }

        internal void display(ListView tg, Dictionary<int, IDTracker> vars, IComparer<IDTracker> order)
        {
            List<IDTracker> rows = new List<IDTracker>(vars.Values);
            foreach (IDTracker row in rows) row.Prepare();
            rows.Sort(order);
            tg.Items.Clear();
            foreach (IDTracker tr in rows)
            {
                tg.Items.Add(new ListViewItem(new string[] {
                    tr.id.ToString(), tr.type + " (" + (int)tr.type + ")", tr.Count.ToString(), tr.Values
                }));
            }
        }
    }
}

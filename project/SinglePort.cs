using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO.Ports;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TuyaMCUAnalyzer
{
    class SinglePort
    {
        ComboBox comboBoxUART;
        Button buttonOpen;
        Label labelState;
        ComboBox comboBoxBaud;
        SerialPort serial;

        byte[] tmpBytes = new byte[2048];
        readonly FrameReader incoming = new FrameReader();
        public delegate void PacketHandlerDelegate(byte[] data);
        PacketHandlerDelegate receiveCallback;
        
        public int totalBytesReceived;
        public SinglePort(Button BT, ComboBox CB, Label LB, PacketHandlerDelegate cb, ComboBox comboBoxBaud)
        {
            this.buttonOpen = BT;
            this.comboBoxUART = CB;
            this.labelState = LB;
            this.receiveCallback = cb;
            this.comboBoxBaud = comboBoxBaud;
            
            buttonOpen.Click += buttonOpen_Click;
        }

        public void ClearPending() { incoming.Clear(); }

        public void runFrame()
        {
            if (serial == null || !serial.IsOpen) return;
            try
            {
                // Bound work per UI tick and preserve partial frames between reads.
                for (int i = 0; i < 8; i++)
                {
                    int available = Math.Min(serial.BytesToRead, tmpBytes.Length);
                    if (available == 0) break;
                    int count = serial.Read(tmpBytes, 0, available);
                    if (count == 0) break;
                    totalBytesReceived += count;
                    foreach (byte[] frame in incoming.Feed(tmpBytes, count, false))
                        receiveCallback(frame);
                }
                labelState.Text = "Buffered: " + incoming.Count + ", total recv: " + totalBytesReceived;
            }
            catch (System.IO.IOException ex) { closePort(); labelState.Text = ex.Message; }
            catch (InvalidOperationException ex) { closePort(); labelState.Text = ex.Message; }
        }

        bool openPort()
        {
            try
            {
                string serialName = comboBoxUART.SelectedItem.ToString();
                int baud = int.Parse(comboBoxBaud.Text);
                serial = new SerialPort(serialName, baud, Parity.None, 8, StopBits.One);
            }
            catch (Exception)
            {
                //addError("Serial port create exception: " + ex.ToString() + Environment.NewLine);
                return true;
            }
            try
            {
                serial.ReadBufferSize = 3000000;
            }
            catch (Exception)
            {
                //addWarning("Setting serial port buffer size exception: " + ex.ToString() + Environment.NewLine);
            }
            try
            {
                serial.Open();
            }
            catch (Exception)
            {
                //addError("Serial port open exception: " + ex.ToString() + Environment.NewLine);
                closePort();
                return true;
            }
            return false;
        }
        public void closePort()
        {
            SerialPort old = serial;
            serial = null;
            incoming.Clear();
            buttonOpen.Text = "Open";
            if (old != null)
            {
                try { old.Dispose(); }
                catch (System.IO.IOException ex) { labelState.Text = ex.Message; }
            }
        }
        void tryOpenPort()
        {
            if (serial != null)
            {
                if (serial.IsOpen)
                    return;
            }
            incoming.Clear();
            if (openPort() == false)
            {
                buttonOpen.Text = "Close";
            }

        }
        private void buttonOpen_Click(object sender, EventArgs e)
        {
            if (serial == null)
            {
                tryOpenPort();
            }
            else
            {
                closePort();
                buttonOpen.Text = "Open";
            }

        }
    }
}


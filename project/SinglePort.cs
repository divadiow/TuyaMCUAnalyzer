using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Windows.Forms;

namespace TuyaMCUAnalyzer
{
    // The reader only queues bytes. The Forms timer owns decoding, controls
    // and session boundaries. No worker waits for a UI callback.
    sealed class SinglePort
    {
        const int QueueLimit = 1024 * 1024;
        readonly ComboBox ports, speeds;
        readonly Button button;
        readonly Label status;
        readonly object gate = new object();
        readonly Queue<Chunk> pending = new Queue<Chunk>();
        readonly Receive receive;
        SerialPort serial;
        int queued;
        long received;
        string failure;
        bool paused;

        sealed class Chunk
        {
            public DateTime Time;
            public byte[] Bytes;
        }

        public delegate void Receive(byte[] data, DateTime time);
        public event EventHandler SessionEnded;

        public SinglePort(Button button, ComboBox ports, Label status, Receive receive, ComboBox speeds)
        {
            this.button = button;
            this.ports = ports;
            this.status = status;
            this.receive = receive;
            this.speeds = speeds;
            button.Click += delegate { if (IsOpen) closePort(); else Open(); };
        }

        public bool IsOpen { get { return serial != null; } }

        public bool Paused
        {
            set
            {
                lock (gate)
                {
                    if (paused == value) return;
                    paused = value;
                    Discard();
                }
            }
        }

        void Discard()
        {
            pending.Clear();
            queued = 0;
            if (serial == null) return;
            try { serial.DiscardInBuffer(); }
            catch (IOException ex) { failure = ex.Message; }
            catch (InvalidOperationException ex) { failure = ex.Message; }
        }

        public void ClearPending()
        {
            lock (gate)
            {
                Discard();
                received = 0;
            }
        }

        void Open()
        {
            SerialPort port = null;
            try
            {
                if (ports.SelectedItem == null) throw new InvalidOperationException("Select a port.");
                port = new SerialPort(ports.SelectedItem.ToString(), int.Parse(speeds.Text), Parity.None, 8, StopBits.One);
                port.ReadTimeout = 10;
                port.Open();
                lock (gate)
                {
                    serial = port;
                    received = 0;
                    failure = null;
                }
                Thread reader = new Thread(new ThreadStart(delegate { Read(port); }));
                reader.IsBackground = true;
                reader.Start();
                ports.Enabled = false;
                button.Text = "Close";
            }
            catch (Exception ex)
            {
                lock (gate) serial = null;
                if (port != null) port.Dispose();
                status.Text = ex.Message;
            }
        }

        void Read(SerialPort port)
        {
            byte[] buffer = new byte[2048];
            while (true)
            {
                lock (gate)
                {
                    // Clear, pause and close cannot interleave with a read.
                    // The instance check also retires a worker after reopen.
                    if (serial != port || failure != null) return;
                    try
                    {
                        int available = Math.Min(port.BytesToRead, buffer.Length);
                        if (available > 0)
                        {
                            int n = port.Read(buffer, 0, available);
                            if (queued + n > QueueLimit)
                            {
                                failure = "Queue full. Capture stopped, data lost.";
                                return;
                            }
                            if (!paused && n > 0)
                            {
                                Chunk chunk = new Chunk { Time = DateTime.Now, Bytes = new byte[n] };
                                Buffer.BlockCopy(buffer, 0, chunk.Bytes, 0, n);
                                pending.Enqueue(chunk);
                                received += n;
                                queued += n;
                            }
                        }
                    }
                    catch (TimeoutException) { }
                    catch (Exception ex) { failure = ex.Message; return; }
                }
                Thread.Sleep(5);
            }
        }

        public void runFrame()
        {
            if (!IsOpen) return;
            for (int i = 0; i < 8; i++)
            {
                Chunk chunk;
                lock (gate)
                {
                    if (pending.Count == 0) break;
                    chunk = pending.Dequeue();
                    queued -= chunk.Bytes.Length;
                }
                receive(chunk.Bytes, chunk.Time);
            }
            string error, summary;
            lock (gate)
            {
                error = queued == 0 ? failure : null;
                summary = serial.PortName + " @ " + serial.BaudRate + " · " + received + " B · queued " + queued;
            }
            if (error != null) { closePort(); status.Text = error; }
            else if (status.Text != summary) status.Text = summary;
        }

        public void closePort()
        {
            SerialPort old;
            lock (gate)
            {
                old = serial;
                if (old == null) return;
                serial = null;
                status.Text = queued == 0 ? "Closed" : "Closed. Discarded " + queued + " queued bytes.";
                pending.Clear();
                queued = 0;
            }
            try { old.Dispose(); }
            catch (IOException ex) { status.Text = ex.Message; }
            button.Text = "Open";
            ports.Enabled = button.Enabled;
            if (SessionEnded != null) SessionEnded(this, EventArgs.Empty);
        }
    }
}

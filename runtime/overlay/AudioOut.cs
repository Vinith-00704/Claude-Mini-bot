// Plays Gemini's voice during Talk live: 24 kHz mono 16-bit audio through the plain Windows waveOut API, so there is
// nothing to install. What comes in waits in a queue of its own (at most a minute of it) and is handed to Windows a tenth
// of a second at a time from a thread of its own. Drop empties the queue and silences what Windows already has, at once:
// that is what happens when the person talks over Gemini. Nothing is written anywhere; Dispose closes the device.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace MiniBot
{
    /// <summary>Where Talk live's sound goes: the speakers (AudioOut), or a stand-in that only counts it.</summary>
    public interface IAudioSink : IDisposable
    {
        /// <summary>Queues 24 kHz mono 16-bit audio to be played after what is already queued.</summary>
        void Play(byte[] pcm24k);
        /// <summary>Forgets everything queued and stops what is playing now.</summary>
        void Drop();
        /// <summary>True while anything is queued or playing.</summary>
        bool Busy { get; }
    }

    public class AudioOut : IAudioSink
    {
        const int Rate = 24000;
        const int PieceBytes = Rate * 2 / 10;        // 100 ms
        const int Buffers = 10;                      // up to a second handed to Windows at a time
        const int MaxQueued = 600;                   // a minute of sound waiting; more than that is not kept
        const uint WAVE_MAPPER = 0xFFFFFFFF;
        const uint WHDR_DONE = 1;

        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat
        {
            public ushort FormatTag, Channels;
            public uint SamplesPerSec, AvgBytesPerSec;
            public ushort BlockAlign, BitsPerSample, Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WaveHeader
        {
            public IntPtr Data;
            public uint BufferLength, BytesRecorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint device, ref WaveFormat fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);

        readonly object gate = new object();
        readonly Queue<byte[]> queue = new Queue<byte[]>();
        readonly IntPtr[] headers = new IntPtr[Buffers];
        readonly IntPtr[] data = new IntPtr[Buffers];
        readonly bool[] inFlight = new bool[Buffers];
        readonly int headerSize = Marshal.SizeOf(typeof(WaveHeader));
        IntPtr device = IntPtr.Zero;
        Thread thread;
        volatile bool stopping;
        volatile bool dropWanted;
        int playing;     // buffers Windows has now

        /// <summary>Opens the default speakers. Throws, with a plain message, when there are none.</summary>
        public void Start()
        {
            var fmt = new WaveFormat
            {
                FormatTag = 1, Channels = 1, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 2,
                BlockAlign = 2, BitsPerSample = 16, Size = 0
            };
            if (waveOutOpen(out device, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                device = IntPtr.Zero;
                throw new InvalidOperationException("No speakers were found to play Gemini's voice.");
            }
            for (int i = 0; i < Buffers; i++)
            {
                data[i] = Marshal.AllocHGlobal(PieceBytes);
                headers[i] = Marshal.AllocHGlobal(headerSize);
                Marshal.StructureToPtr(new WaveHeader(), headers[i], false);
            }
            thread = new Thread(Loop) { IsBackground = true, Name = "Talk live sound" };
            thread.Start();
        }

        public bool Busy
        {
            get { lock (gate) return queue.Count > 0 || playing > 0; }
        }

        public void Play(byte[] pcm24k)
        {
            if (pcm24k == null || stopping) return;
            int length = pcm24k.Length & ~1;
            lock (gate)
            {
                for (int at = 0; at < length && queue.Count < MaxQueued; at += PieceBytes)
                {
                    int n = Math.Min(PieceBytes, length - at);
                    var piece = new byte[n];
                    Buffer.BlockCopy(pcm24k, at, piece, 0, n);
                    queue.Enqueue(piece);
                }
            }
        }

        public void Drop()
        {
            lock (gate)
            {
                queue.Clear();
                dropWanted = true;
            }
        }

        void Loop()
        {
            while (!stopping)
            {
                try { Pump(); }
                catch (Exception e) { App.Log("talk live sound: " + e.GetType().Name); }
                Thread.Sleep(15);
            }
        }

        /// <summary>Takes back what Windows has played, and hands it the next pieces.</summary>
        void Pump()
        {
            if (device == IntPtr.Zero) return;
            if (dropWanted)
            {
                dropWanted = false;
                waveOutReset(device);      // every buffer comes back at once, marked done
            }
            for (int i = 0; i < Buffers; i++)
            {
                if (!inFlight[i]) continue;
                var hdr = (WaveHeader)Marshal.PtrToStructure(headers[i], typeof(WaveHeader));
                if ((hdr.Flags & WHDR_DONE) == 0) continue;
                waveOutUnprepareHeader(device, headers[i], headerSize);
                inFlight[i] = false;
                lock (gate) playing--;
            }
            for (int i = 0; i < Buffers; i++)
            {
                if (inFlight[i]) continue;
                byte[] piece;
                lock (gate)
                {
                    if (queue.Count == 0 || dropWanted) return;
                    piece = queue.Dequeue();
                    playing++;
                }
                Marshal.Copy(piece, 0, data[i], piece.Length);
                var hdr = new WaveHeader { Data = data[i], BufferLength = (uint)piece.Length };
                Marshal.StructureToPtr(hdr, headers[i], false);
                waveOutPrepareHeader(device, headers[i], headerSize);
                inFlight[i] = true;
                if (waveOutWrite(device, headers[i], headerSize) != 0)
                {
                    waveOutUnprepareHeader(device, headers[i], headerSize);
                    inFlight[i] = false;
                    lock (gate) playing--;
                }
            }
        }

        public void Dispose()
        {
            stopping = true;
            lock (gate) queue.Clear();
            if (thread != null && thread != Thread.CurrentThread) thread.Join(1000);
            if (device == IntPtr.Zero) return;
            try
            {
                waveOutReset(device);
                for (int i = 0; i < Buffers; i++)
                {
                    if (inFlight[i]) waveOutUnprepareHeader(device, headers[i], headerSize);
                    inFlight[i] = false;
                    Marshal.FreeHGlobal(headers[i]);
                    Marshal.FreeHGlobal(data[i]);
                }
                waveOutClose(device);
            }
            catch (Exception) { }
            device = IntPtr.Zero;
            lock (gate) playing = 0;
        }
    }
}

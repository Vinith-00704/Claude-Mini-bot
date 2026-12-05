// Voice ID: tells the owner's voice from anyone else's, on this PC only. A small speaker model (sherpa-onnx with
// 3D-Speaker's CAM++ English model, installed once by `runtime/speech/install.ps1 -VoiceId`) turns a stretch of
// 16 kHz speech into a vector; Score compares that vector with the owner's voiceprint by cosine similarity.
//
// The engine is loaded on first use. A missing or broken install only means Available is false; nothing here
// throws, and nothing here ever says Owner without the engine and a voiceprint. Audio and vectors stay in memory:
// this class stores nothing. Unsure counts as someone else for every caller.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace MiniBot
{
    public class VoiceId : IDisposable
    {
        // The thresholds, in one place (cosine similarity, -1 to 1). The owner tunes them after enrolling.
        /// <summary>At or above this the speaker is the owner.</summary>
        public const double OwnerAbove = 0.60;
        /// <summary>At or above this an owner turn is certain enough to be learned into the adaptive set.</summary>
        public const double LearnAbove = 0.75;
        /// <summary>Below this the speaker is someone else; between this and OwnerAbove it is Unsure.</summary>
        public const double OtherBelow = 0.40;
        /// <summary>Shorter speech than this is too little to tell: Unsure.</summary>
        public const double MinSeconds = 1.5;
        /// <summary>Only this much of a long stretch is used, to keep each check quick.</summary>
        public const double MaxSeconds = 20;

        public enum Verdict { Owner, Other, Unsure }

        public class Result
        {
            public Verdict Who;
            /// <summary>The cosine similarity to the voiceprint, or 0 when there was nothing to compare.</summary>
            public double Score;
            /// <summary>An owner turn this sure may be posted to /v1/voiceid/learn.</summary>
            public bool Learn;
        }

        /// <summary>The voiceprint as the runtime's POST /v1/voiceid/print returns it.</summary>
        public class Print
        {
            public double[][] Enrolment = new double[0][];
            public double[][] Adaptive = new double[0][];

            public bool Empty { get { return Enrolment.Length == 0; } }

            /// <summary>Reads `{ enrolment: number[][], adaptive: number[][] }`; anything malformed reads as empty.</summary>
            public static Print From(Dictionary<string, object> reply)
            {
                var print = new Print();
                try
                {
                    print.Enrolment = Vectors(Json.Arr(reply, "enrolment"));
                    print.Adaptive = Vectors(Json.Arr(reply, "adaptive"));
                }
                catch (Exception)
                {
                    print.Enrolment = new double[0][];
                    print.Adaptive = new double[0][];
                }
                return print;
            }

            static double[][] Vectors(object[] list)
            {
                var vectors = new List<double[]>();
                foreach (object item in list)
                {
                    var values = item as object[];
                    if (values == null || values.Length == 0) continue;
                    var v = new double[values.Length];
                    for (int i = 0; i < values.Length; i++) v[i] = Convert.ToDouble(values[i], System.Globalization.CultureInfo.InvariantCulture);
                    vectors.Add(v);
                }
                return vectors.ToArray();
            }
        }

        const int SampleRate = 16000;
        const string EngineFile = "sherpa-onnx-c-api.dll";
        const string ModelFile = "3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx";
        const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;

        [StructLayout(LayoutKind.Sequential)]
        struct ExtractorConfig
        {
            public IntPtr Model;
            public int NumThreads;
            public int Debug;
            public IntPtr Provider;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr SherpaOnnxCreateSpeakerEmbeddingExtractor(ref ExtractorConfig config);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern void SherpaOnnxDestroySpeakerEmbeddingExtractor(IntPtr extractor);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern int SherpaOnnxSpeakerEmbeddingExtractorDim(IntPtr extractor);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr SherpaOnnxSpeakerEmbeddingExtractorCreateStream(IntPtr extractor);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern void SherpaOnnxOnlineStreamAcceptWaveform(IntPtr stream, int sampleRate, float[] samples, int n);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern void SherpaOnnxOnlineStreamInputFinished(IntPtr stream);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern int SherpaOnnxSpeakerEmbeddingExtractorIsReady(IntPtr extractor, IntPtr stream);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr SherpaOnnxSpeakerEmbeddingExtractorComputeEmbedding(IntPtr extractor, IntPtr stream);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern void SherpaOnnxSpeakerEmbeddingExtractorDestroyEmbedding(IntPtr embedding);
        [DllImport(EngineFile, CallingConvention = CallingConvention.Cdecl)]
        static extern void SherpaOnnxDestroyOnlineStream(IntPtr stream);

        readonly object gate = new object();
        IntPtr extractor = IntPtr.Zero;
        int dim;
        bool tried;

        /// <summary>Where `install.ps1 -VoiceId` puts the engine and the model.</summary>
        public static string Folder
        {
            get
            {
                string root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(root)) root = Path.GetTempPath();
                return Path.Combine(Path.Combine(Path.Combine(root, "ClaudeMiniBot"), "speech"), "voiceid");
            }
        }

        /// <summary>True once the engine and model are loaded. The first read loads them (a fraction of a second).</summary>
        public bool Available
        {
            get
            {
                lock (gate)
                {
                    if (!tried) { tried = true; Load(); }
                    return extractor != IntPtr.Zero;
                }
            }
        }

        /// <summary>The length of the vectors Embed returns, or 0 without the engine.</summary>
        public int Size { get { return Available ? dim : 0; } }

        void Load()
        {
            IntPtr model = IntPtr.Zero, provider = IntPtr.Zero;
            try
            {
                string engine = Path.Combine(Folder, EngineFile);
                string modelPath = Path.Combine(Folder, ModelFile);
                if (!File.Exists(engine) || !File.Exists(modelPath) || !Environment.Is64BitProcess) return;
                // Loading by full path first makes the DllImports below bind to this copy, and lets Windows find
                // onnxruntime.dll beside it rather than anywhere on the search path.
                if (LoadLibraryEx(engine, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH) == IntPtr.Zero) return;
                model = Utf8(modelPath);
                provider = Utf8("cpu");
                var config = new ExtractorConfig { Model = model, NumThreads = 2, Debug = 0, Provider = provider };
                IntPtr made = SherpaOnnxCreateSpeakerEmbeddingExtractor(ref config);
                if (made == IntPtr.Zero) return;
                int size = SherpaOnnxSpeakerEmbeddingExtractorDim(made);
                if (size < 64 || size > 1024) { SherpaOnnxDestroySpeakerEmbeddingExtractor(made); return; }
                dim = size;
                extractor = made;
            }
            catch (Exception)
            {
                extractor = IntPtr.Zero;
            }
            finally
            {
                if (model != IntPtr.Zero) Marshal.FreeHGlobal(model);
                if (provider != IntPtr.Zero) Marshal.FreeHGlobal(provider);
            }
        }

        static IntPtr Utf8(string text)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
            IntPtr p = Marshal.AllocHGlobal(bytes.Length + 1);
            Marshal.Copy(bytes, 0, p, bytes.Length);
            Marshal.WriteByte(p, bytes.Length, 0);
            return p;
        }

        /// <summary>
        /// The speaker vector (unit length) of 16 kHz mono 16-bit audio, or null when the engine is missing, the audio
        /// is shorter than MinSeconds, or anything fails.
        /// </summary>
        public double[] Embed(byte[] pcm16k)
        {
            if (pcm16k == null || pcm16k.Length < (int)(MinSeconds * SampleRate) * 2) return null;
            if (!Available) return null;
            int count = Math.Min(pcm16k.Length / 2, (int)(MaxSeconds * SampleRate));
            int skip = pcm16k.Length / 2 - count;
            var samples = new float[count];
            for (int i = 0; i < count; i++) samples[i] = BitConverter.ToInt16(pcm16k, (skip + i) * 2) / 32768f;
            lock (gate)
            {
                IntPtr stream = IntPtr.Zero, vector = IntPtr.Zero;
                try
                {
                    stream = SherpaOnnxSpeakerEmbeddingExtractorCreateStream(extractor);
                    if (stream == IntPtr.Zero) return null;
                    SherpaOnnxOnlineStreamAcceptWaveform(stream, SampleRate, samples, count);
                    SherpaOnnxOnlineStreamInputFinished(stream);
                    if (SherpaOnnxSpeakerEmbeddingExtractorIsReady(extractor, stream) == 0) return null;
                    vector = SherpaOnnxSpeakerEmbeddingExtractorComputeEmbedding(extractor, stream);
                    if (vector == IntPtr.Zero) return null;
                    var raw = new float[dim];
                    Marshal.Copy(vector, raw, 0, dim);
                    var result = new double[dim];
                    for (int i = 0; i < dim; i++) result[i] = raw[i];
                    return Unit(result);
                }
                catch (Exception)
                {
                    return null;
                }
                finally
                {
                    if (vector != IntPtr.Zero) SherpaOnnxSpeakerEmbeddingExtractorDestroyEmbedding(vector);
                    if (stream != IntPtr.Zero) SherpaOnnxDestroyOnlineStream(stream);
                }
            }
        }

        /// <summary>
        /// Compares a vector from Embed with the voiceprint. The voiceprint's centre is the mean of the enrolment
        /// samples, and, once the adaptive set has samples, the even blend of that and the adaptive set's mean, so the
        /// five enrolment samples always weigh half however much has been learned.
        /// </summary>
        public Result Score(double[] embedding, Print print)
        {
            var unsure = new Result { Who = Verdict.Unsure, Score = 0, Learn = false };
            if (embedding == null || print == null || print.Empty || !Available) return unsure;
            double[] centre = Mean(print.Enrolment, embedding.Length);
            if (centre == null) return unsure;
            double[] learned = Mean(print.Adaptive, embedding.Length);
            if (learned != null)
            {
                for (int i = 0; i < centre.Length; i++) centre[i] = (centre[i] + learned[i]) / 2;
                centre = Unit(centre);
                if (centre == null) return unsure;
            }
            double score = Cosine(embedding, centre);
            if (double.IsNaN(score)) return unsure;
            var result = new Result { Score = score };
            if (score >= OwnerAbove) result.Who = Verdict.Owner;
            else if (score < OtherBelow) result.Who = Verdict.Other;
            else result.Who = Verdict.Unsure;
            result.Learn = result.Who == Verdict.Owner && score >= LearnAbove;
            return result;
        }

        /// <summary>The unit-length mean of the unit-length vectors of the given size, or null when there are none.</summary>
        static double[] Mean(double[][] vectors, int size)
        {
            if (vectors == null || size == 0) return null;
            var sum = new double[size];
            int used = 0;
            foreach (double[] v in vectors)
            {
                double[] u = v != null && v.Length == size ? Unit(v) : null;
                if (u == null) continue;
                for (int i = 0; i < size; i++) sum[i] += u[i];
                used++;
            }
            return used == 0 ? null : Unit(sum);
        }

        static double[] Unit(double[] v)
        {
            double norm = 0;
            foreach (double x in v)
            {
                if (double.IsNaN(x) || double.IsInfinity(x)) return null;
                norm += x * x;
            }
            norm = Math.Sqrt(norm);
            if (norm < 1e-9) return null;
            var u = new double[v.Length];
            for (int i = 0; i < v.Length; i++) u[i] = v[i] / norm;
            return u;
        }

        /// <summary>Cosine similarity of two vectors of the same length; NaN when either is empty or zero.</summary>
        public static double Cosine(double[] a, double[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return double.NaN;
            double dot = 0, na = 0, nb = 0;
            for (int i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
            if (na < 1e-18 || nb < 1e-18) return double.NaN;
            return dot / Math.Sqrt(na * nb);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (extractor != IntPtr.Zero) { try { SherpaOnnxDestroySpeakerEmbeddingExtractor(extractor); } catch (Exception) { } }
                extractor = IntPtr.Zero;
                tried = true;
            }
        }
    }
}

// Talk live, apart from the windows: the microphone it opens, the order things start and end in, the tool calls handed
// to the runtime with who spoke, and voice ID's check of who that was. App (AppTalkLive.cs) only shows it and switches it.
//
// The order is what keeps the promises:
// - Starting: the runtime's token (POST /v1/live/token, which refuses without the owner's yes to Gemini), then the
//   indicator (POST /v1/voice live), then the session; the microphone opens only once Google says the session is set up.
// - Ending, for any reason and from any thread: the sending stops first (queues dropped, connection cut, and the sending
//   thread confirmed out), then the microphone closes, then the sound stops; only after that is the runtime told
//   (POST /v1/live/end), the indicator taken down (POST /v1/voice live false) and the ring cleared.
// Every call to the runtime for a talk goes through one queue (Lane), so an end is never overtaken by the next start.
// Nothing here is ever written to disk, and nothing here starts by itself: only Start, which App calls from the person's
// toggle, key or click.

using System;
using System.Collections.Generic;
using System.Threading;

namespace MiniBot
{
    /// <summary>Talk live's microphone: the real one (LiveMic), or a stand-in for checking the rest.</summary>
    public interface ILiveMic : IDisposable
    {
        /// <summary>Handed each 100 ms of 16 kHz mono 16-bit audio, on the microphone's own thread.</summary>
        Action<byte[]> Chunk { get; set; }
        /// <summary>The microphone could not be opened (a plain sentence).</summary>
        event Action<string> Failed;
        void Start();
    }

    /// <summary>The default microphone, read on a thread of its own while Talk live is on. It keeps nothing.</summary>
    public class LiveMic : ILiveMic
    {
        Thread thread;
        volatile bool stopping;
        volatile Action<byte[]> chunk;

        public Action<byte[]> Chunk { get { return chunk; } set { chunk = value; } }
        public event Action<string> Failed;

        public void Start()
        {
            // Closed before it started (the talk ended in between): the microphone is never opened.
            if (stopping) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "Talk live microphone" };
            thread.Start();
        }

        void Loop()
        {
            Recorder recorder = null;
            if (stopping) return;
            try
            {
                recorder = new Recorder { KeepAudio = false };
                recorder.Chunk = delegate (byte[] c)
                {
                    var take = chunk;
                    if (take != null && !stopping) take(c);
                };
                recorder.Start();
            }
            catch (Exception e)
            {
                if (recorder != null) recorder.Dispose();
                var failed = Failed;
                if (failed != null && !stopping) failed(e is InvalidOperationException ? e.Message : "the microphone could not be opened.");
                return;
            }
            try
            {
                while (!stopping)
                {
                    recorder.Poll();
                    Thread.Sleep(30);
                }
            }
            catch (Exception) { }
            finally { recorder.Dispose(); }
        }

        /// <summary>Closes the microphone (within a moment: its thread lets go of it on its next turn).</summary>
        public void Dispose()
        {
            stopping = true;
            chunk = null;
            if (thread != null && thread != Thread.CurrentThread) thread.Join(1000);
        }
    }

    /// <summary>
    /// Voice ID's question, "is this the owner?", for 16 kHz speech: "owner", "other", "unsure", or "none" when there is
    /// nothing to check against (voice ID is off or there is no voiceprint). It fails closed: no engine, no voiceprint that
    /// can be read, too little audio or any error is "unsure", which counts as someone else everywhere. Never call it on the
    /// window thread: the first use loads the engine (about half a second) and it asks the runtime for the voiceprint.
    /// </summary>
    public class VoiceGate : IDisposable
    {
        public const string Owner = "owner", Other = "other", Unsure = "unsure", None = "none";
        /// <summary>Mode: there is a voiceprint, so each stretch is checked.</summary>
        public const string Check = "check";
        const long NoneKeptMs = 30 * 1000;

        readonly Api api;
        readonly object sync = new object();
        VoiceId engine;
        VoiceId.Print kept;            // the voiceprint, in memory for one talk; dropped when it ends or after it learned
        long noneUntil;                // "there is no voiceprint" is believed this long
        /// <summary>The setting `voice.voiceId`, as the state last said. Off: no check is made ("none").</summary>
        public volatile bool SettingOn = true;

        public VoiceGate(Api api) { this.api = api; }

        VoiceId Engine
        {
            get { lock (sync) { if (engine == null) engine = new VoiceId(); return engine; } }
        }

        /// <summary>Loads the engine ahead of the first check, on a pool thread.</summary>
        public void Warm()
        {
            if (!SettingOn) return;
            ThreadPool.QueueUserWorkItem(delegate { try { bool ready = Engine.Available; } catch (Exception) { } });
        }

        /// <summary>Forgets the voiceprint held for a talk.</summary>
        public void ForgetPrint()
        {
            lock (sync) { kept = null; noneUntil = 0; }
        }

        /// <summary>
        /// Whether a check applies now: None (voice ID off, or no voiceprint), Check (there is a voiceprint to check against),
        /// or Unsure (the voiceprint could not be read: fail closed). `forTalk` keeps the voiceprint for the rest of the talk.
        /// </summary>
        public string Mode(bool forTalk)
        {
            if (!SettingOn) return None;
            try
            {
                bool none;
                var print = PrintFor(forTalk, out none);
                if (none) return None;
                return print == null || print.Empty ? Unsure : Check;
            }
            catch (Exception) { return Unsure; }
        }

        /// <summary>
        /// One piece of speech (about 3 s), on its own: one vector, one verdict. An owner verdict carries that vector, and
        /// whether it was sure enough to learn from. Too short, no engine, no voiceprint that can be read, or any error: unsure.
        /// </summary>
        public StretchVerdict Score(byte[] pcm16k, bool forTalk)
        {
            if (!SettingOn) return StretchVerdict.Of(None);
            try
            {
                bool none;
                var print = PrintFor(forTalk, out none);
                if (none) return StretchVerdict.Of(None);
                if (print == null || print.Empty) return StretchVerdict.Of(Unsure);
                var id = Engine;
                if (!id.Available) return StretchVerdict.Of(Unsure);
                var v = id.Embed(pcm16k);
                if (v == null) return StretchVerdict.Of(Unsure);
                var r = id.Score(v, print);
                if (r.Who == VoiceId.Verdict.Other) return StretchVerdict.Of(Other);
                if (r.Who != VoiceId.Verdict.Owner) return StretchVerdict.Of(Unsure);
                return new StretchVerdict { Who = Owner, Score = r.Score, Learnable = r.Learn, Vector = v };
            }
            catch (Exception) { return StretchVerdict.Of(Unsure); }
        }

        /// <summary>
        /// A stretch cut into pieces as Talk live cuts them while it listens: every 3 s; what is left at the end is a piece of
        /// its own from 1.5 s, else the stretch's last 3 s. A stretch under 3 s is one piece.
        /// </summary>
        static List<byte[]> Pieces(byte[] pcm)
        {
            const int Piece = 3 * 32000;
            var pieces = new List<byte[]>();
            if (pcm == null || pcm.Length == 0) { pieces.Add(new byte[0]); return pieces; }
            int whole = pcm.Length / Piece;
            for (int i = 0; i < whole; i++)
            {
                var p = new byte[Piece];
                Buffer.BlockCopy(pcm, i * Piece, p, 0, Piece);
                pieces.Add(p);
            }
            int left = pcm.Length - whole * Piece;
            if (left > 0)
            {
                int from = left >= Piece / 2 || whole == 0 ? whole * Piece : pcm.Length - Piece;
                var p = new byte[pcm.Length - from];
                Buffer.BlockCopy(pcm, from, p, 0, p.Length);
                pieces.Add(p);
            }
            return pieces;
        }

        /// <summary>
        /// A window's speaker from its pieces' verdicts: "other" if any piece was someone else; "owner" only when there is at
        /// least one piece and every one was the owner; otherwise (none at all, unsure, unscored, failed) "unsure".
        /// </summary>
        public static string Combine(StretchVerdict[] verdicts)
        {
            if (verdicts == null || verdicts.Length == 0) return Unsure;
            bool allOwner = true;
            foreach (var v in verdicts)
            {
                if (v != null && v.Who == Other) return Other;
                if (v == null || v.Who != Owner) allOwner = false;
            }
            return allOwner ? Owner : Unsure;
        }

        /// <summary>
        /// Learns from a window that was the owner's in every piece, each sure enough: one piece's own vector (the surest),
        /// never a blend. Anything else learns nothing. Called only for a window decided "owner".
        /// </summary>
        public void LearnFrom(StretchVerdict[] verdicts)
        {
            if (Combine(verdicts) != Owner) return;
            StretchVerdict best = null;
            foreach (var v in verdicts)
            {
                if (!v.Learnable || v.Vector == null) return;
                if (best == null || v.Score > best.Score) best = v;
            }
            if (best != null) Learn(best.Vector);
        }

        /// <summary>
        /// Who said one utterance (the old voice path: what followed the name, or the listening after a reply). Its stretches
        /// of speech are cut into pieces and each piece is scored on its own, by the same rule as a window in Talk live:
        /// noticeable audio that no stretch covers makes it unsure. Nothing from an earlier utterance is used. Never on the
        /// window thread.
        /// </summary>
        public string Judge(byte[] pcm16k, bool forTalk)
        {
            string mode = Mode(forTalk);
            if (mode != Check) return mode;
            try
            {
                bool stray;
                var stretches = SpeechFinder.Split(pcm16k, out stray);
                var verdicts = new List<StretchVerdict>();
                foreach (var stretch in stretches)
                    foreach (var piece in Pieces(stretch)) verdicts.Add(Score(piece, forTalk));
                var all = verdicts.ToArray();
                string who = Combine(all);
                if (who == Owner && stray) return Unsure;
                if (who == Owner) LearnFrom(all);
                return who == None ? Unsure : who;
            }
            catch (Exception) { return Unsure; }
        }

        VoiceId.Print PrintFor(bool forTalk, out bool none)
        {
            none = false;
            long now = Helpers.NowMs();
            if (forTalk)
            {
                lock (sync)
                {
                    if (kept != null) return kept;
                    if (noneUntil > now) { none = true; return null; }
                }
            }
            var reply = api.Overlay("/v1/voiceid/print", null);
            object raw;
            // An answer without the field is not "no voiceprint": it is something wrong, and that is "unsure".
            if (!reply.TryGetValue("print", out raw)) throw new InvalidOperationException();
            if (raw == null)
            {
                none = true;
                if (forTalk) lock (sync) noneUntil = now + NoneKeptMs;
                return null;
            }
            var found = raw as Dictionary<string, object>;
            if (found == null) throw new InvalidOperationException();
            var print = VoiceId.Print.From(found);
            if (forTalk) lock (sync) kept = print;
            return print;
        }

        /// <summary>How many times a sample was offered to /v1/voiceid/learn (the runtime may still refuse it).</summary>
        public int LearnCalls;

        void Learn(double[] vector)
        {
            Interlocked.Increment(ref LearnCalls);
            try
            {
                var reply = api.Overlay("/v1/voiceid/learn", new Dictionary<string, object> { { "embedding", vector } });
                if (Json.Bool(reply, "learned")) lock (sync) kept = null;
            }
            catch (ApiException) { }
        }

        public void Dispose()
        {
            lock (sync)
            {
                kept = null;
                if (engine != null) engine.Dispose();
            }
        }
    }

    /// <summary>One thread that runs its jobs in order. Dispose lets it finish what it has (for a bounded time).</summary>
    class Lane
    {
        readonly Queue<Action> jobs = new Queue<Action>();
        readonly Thread thread;
        bool closed;

        public Lane()
        {
            thread = new Thread(Loop) { IsBackground = true, Name = "Talk live runtime calls" };
            thread.Start();
        }

        public void Post(Action job)
        {
            lock (jobs)
            {
                if (closed) return;
                jobs.Enqueue(job);
                Monitor.Pulse(jobs);
            }
        }

        void Loop()
        {
            for (;;)
            {
                Action job;
                lock (jobs)
                {
                    while (jobs.Count == 0 && !closed) Monitor.Wait(jobs);
                    if (jobs.Count == 0) return;
                    job = jobs.Dequeue();
                }
                try { job(); } catch (Exception) { }
            }
        }

        public bool Finish(int ms)
        {
            lock (jobs) { closed = true; Monitor.PulseAll(jobs); }
            return thread == Thread.CurrentThread || thread.Join(ms);
        }
    }

    public class TalkLive : IDisposable
    {
        // Why it ended, as the person sees it (the session's own reasons are in GeminiLive).
        public const string SaidOff = "Talk live is off.";
        public const string SaidStop = "You said stop, so Talk live is off.";
        public const string EndLocked = "The PC was locked, so Talk live is off.";
        public const string EndSleep = "The PC is going to sleep, so Talk live is off.";
        public const string EndTrust = "Talking through Google's Gemini was turned off, so Talk live is off.";
        public const string EndByCompanion = "The companion ended Talk live.";
        public const string EndCompanionGone = "The companion stopped, so Talk live is off.";
        public const string NoIndicator = "Talk live couldn't show that the microphone is on, so it didn't start.";
        public const string NoGemini = "Talk live can't reach Gemini right now.";
        public const string NoSound = "Talk live couldn't play sound, so it didn't start.";
        const string TalkNotOn = "Talk live is not on.";
        const string ShownToPerson = "shown to the person";
        const string OnlyOwner = "Only the owner can ask me to do that.";
        const string CouldNotTell = "I couldn't tell it was your voice. Say it again, or type it.";
        const string FailedAnswer = "failed: that didn't work.";

        readonly Api api, patient;
        readonly VoiceGate gate;
        readonly Lane lane = new Lane();
        readonly object sync = new object();
        volatile string phase = "off";      // off, starting (token, indicator, connecting), on (the microphone is open)
        int generation;                      // every start and every end moves it on: late news from an older talk is dropped
        volatile bool confirmed;             // the runtime has the indicator on for this talk
        GeminiLive live;
        ILiveMic mic;
        IAudioSink sink;
        volatile string note;                // "Claude finished." / "Claude failed.", waiting for the Windows voice to finish
        volatile bool localSpeaking;
        int closing;                         // ends still stopping their sending (Shows stays true until they are done)

        /// <summary>Makes the microphone (a test gives its own).</summary>
        public Func<ILiveMic> MicMaker = delegate { return new LiveMic(); };
        /// <summary>Makes the speakers' player (a test gives its own).</summary>
        public Func<IAudioSink> SinkMaker = delegate { var a = new AudioOut(); a.Start(); return a; };
        /// <summary>The voice state to go back to when the talk ends ("standby" while the name listener runs).</summary>
        public Func<string> IdleVoiceState = delegate { return "idle"; };
        /// <summary>A clock and a network check for the session (null: the real ones).</summary>
        public Func<long> Clock;
        public Func<bool> NetworkUp;

        // Raised on worker threads; App marshals them to the window thread.
        public event Action Opened;
        public event Action<string> Heard, Said, TurnEnded, Ended;
        /// <summary>What a local tool shows (to-dos, events): for the bubble alone. True when it should be read out too.</summary>
        public event Action<string, bool> Shown;
        /// <summary>A request went to Claude: its prompt id, and the person's words as sent.</summary>
        public event Action<string, string> HandedOff;

        public TalkLive(Api api, Api patient, VoiceGate gate)
        {
            this.api = api;
            this.patient = patient;
            this.gate = gate;
        }

        public string Phase { get { return phase; } }
        /// <summary>Starting or on: the microphone is Talk live's.</summary>
        public bool On { get { return phase != "off"; } }
        /// <summary>The ring and the tray's words show: the talk is on, or still closing (its sending not yet confirmed stopped).</summary>
        public bool Shows { get { return phase != "off" || Volatile.Read(ref closing) > 0; } }
        /// <summary>The runtime has said the indicator is on for this talk.</summary>
        public bool Confirmed { get { return confirmed; } }
        public bool OutputBusy { get { var s = sink; return s != null && s.Busy; } }

        /// <summary>The Windows voice is speaking (or just was): the microphone is held back unless the person uses headphones.</summary>
        public bool LocalSpeaking
        {
            set
            {
                localSpeaking = value;
                var l = live;
                if (l != null) l.LocalSpeaking = value;
            }
        }

        bool Current(int g) { return g == Volatile.Read(ref generation) && phase != "off"; }

        /// <summary>Starts a talk (the person switched it on). False when one is already starting or on.</summary>
        public bool Start(bool headphones)
        {
            int g;
            lock (sync)
            {
                if (phase != "off") return false;
                phase = "starting";
                g = ++generation;
                confirmed = false;
                note = null;
            }
            lane.Post(delegate { Open(g, headphones); });
            return true;
        }

        void Open(int g, bool headphones)
        {
            // Anything unexpected while starting ends the talk plainly: it never stays "starting".
            try { OpenNow(g, headphones); }
            catch (Exception) { End(GeminiLive.EndBroken, "error", g); }
        }

        void OpenNow(int g, bool headphones)
        {
            if (!Current(g)) return;
            LiveToken token;
            try { token = LiveToken.From(patient.Overlay("/v1/live/token", null)); }
            catch (ApiException e)
            {
                // The runtime's own plain sentence (no key, no yes, the key refused, no live model); never a secret.
                End(e.Status == 0 ? EndCompanionGone : e.Message, "token", g);
                return;
            }
            if (token == null) { End(NoGemini, "token", g); return; }
            if (!Current(g)) { token.Zero(); return; }
            // The indicator before anything is heard.
            try { api.Overlay("/v1/voice", new Dictionary<string, object> { { "state", "listening" }, { "live", true } }); }
            catch (ApiException) { token.Zero(); End(NoIndicator, "indicator", g); return; }
            IAudioSink output;
            try { output = SinkMaker(); }
            catch (Exception e)
            {
                token.Zero();
                End(e is InvalidOperationException ? e.Message : NoSound, "sound", g);
                return;
            }
            var session = new GeminiLive { Output = output, LocalSpeaking = localSpeaking };
            if (Clock != null) session.Clock = Clock;
            if (NetworkUp != null) session.NetworkUp = NetworkUp;
            session.Renew = delegate
            {
                if (!Current(g)) return null;
                try { return LiveToken.From(patient.Overlay("/v1/live/token", null)); }
                catch (ApiException) { return null; }
            };
            session.Opened += delegate { OnOpened(g, session); };
            session.Heard += delegate (string text) { if (Current(g)) Raise(Heard, text); };
            session.Said += delegate (string text) { if (Current(g)) Raise(Said, text); };
            session.TurnEnded += delegate (string words) { OnTurnEnded(g, words); };
            // Voice ID scores each stretch of speech on its own as it ends (on a pool thread); a call carries its turn's verdicts.
            session.Score = delegate (byte[] stretch) { return gate.Score(stretch, true); };
            session.ToolCalled += delegate (LiveCall[] calls, string words, WindowVerdict window) { OnTools(g, session, calls, words, window); };
            session.Failed += delegate (string reason) { End(reason, "gemini", g); };
            lock (sync)
            {
                if (!Current(g)) { output.Dispose(); token.Zero(); return; }
                confirmed = true;
                live = session;
                sink = output;
            }
            gate.Warm();
            session.Start(token, token.Model, headphones);
        }

        void OnOpened(int g, GeminiLive session)
        {
            ILiveMic m;
            lock (sync)
            {
                if (!Current(g) || mic != null || live != session) return;
                try { m = MicMaker(); }
                catch (Exception) { m = null; }
                mic = m;
            }
            if (m == null) { End("Talk live couldn't use the microphone.", "mic", g); return; }
            m.Failed += delegate (string why) { End("Talk live couldn't use the microphone: " + why, "mic", g); };
            m.Chunk = session.Feed;
            // Ended in the meantime: End has closed this microphone already, and it is never opened.
            if (!Current(g)) return;
            try { m.Start(); }
            catch (Exception) { End("Talk live couldn't use the microphone.", "mic", g); return; }
            lock (sync) { if (Current(g)) phase = "on"; }
            if (Current(g)) Raise(Opened);
        }

        void OnTurnEnded(int g, string words)
        {
            if (!Current(g)) return;
            if (TalkLiveStop.Is(words)) { End(SaidStop, "spoken", g); return; }
            Raise(TurnEnded, words);
        }

        /// <summary>
        /// Gemini's tool calls: each goes to the runtime with who spoke, and the runtime's result goes back to Gemini. Who spoke
        /// is the window's (everything heard since the last decision): "other" when any piece was someone else's; "owner" only
        /// when the window is clean (nothing still being heard or unscored, no stray audio, no late words of a refused decision,
        /// no lost connection) and has pieces, every one the owner's; "unsure" otherwise; "none" with no voiceprint.
        /// What a tool shows stays here; a hand-off's prompt id goes to App so Claude's answer is read by the Windows voice.
        /// </summary>
        void OnTools(int g, GeminiLive session, LiveCall[] calls, string words, WindowVerdict window)
        {
            if (!Current(g)) return;
            string who = Speaker(gate.Mode(true), window);
            // A window that was the owner's in every piece may teach the voiceprint, from one piece's own vector.
            if (who == VoiceGate.Owner) gate.LearnFrom(window.Pieces);
            foreach (var call in calls)
            {
                if (!Current(g)) return;
                string result = FailedAnswer;
                try
                {
                    var body = new Dictionary<string, object>
                    {
                        { "speaker", who }, { "tool", call.Name }, { "args", call.Args }, { "transcript", words ?? "" }
                    };
                    var reply = patient.Overlay("/v1/live/turn", body);
                    result = Json.Str(reply, "result", FailedAnswer);
                    string promptId = Json.Str(reply, "promptId");
                    string shown = Json.Str(reply, "shown");
                    if (promptId.Length > 0 && Current(g)) Raise(HandedOff, promptId, words ?? "");
                    if (shown.Length > 0 && Current(g)) Raise(Shown, shown, result == ShownToPerson);
                    if (result == OnlyOwner && who == VoiceGate.Unsure && Current(g)) Raise(Shown, CouldNotTell, false);
                }
                catch (ApiException e)
                {
                    if (e.Status == 409 && e.Message == TalkNotOn) { End(EndByCompanion, "runtime", g); return; }
                    if (e.Status == 403) { End(EndTrust, "trust", g); return; }
                    result = e.Status == 0 ? FailedAnswer : "failed: " + e.Message;
                }
                if (!Current(g)) return;
                session.Respond(call.Id, call.Name, result);
            }
        }

        /// <summary>The speaker posted for a window: the gate's mode, then the window's pieces and flags (fail closed).</summary>
        public static string Speaker(string mode, WindowVerdict window)
        {
            if (mode != VoiceGate.Check) return mode;
            if (window == null) return VoiceGate.Unsure;
            string who = VoiceGate.Combine(window.Pieces);
            if (who == VoiceGate.Other) return VoiceGate.Other;
            return who == VoiceGate.Owner && window.Clean ? VoiceGate.Owner : VoiceGate.Unsure;
        }

        /// <summary>Claude finished (or failed) a request handed over in this talk: Gemini is told that, and nothing else.</summary>
        public void ClaudeDone(bool failed)
        {
            if (On) note = failed ? "Claude failed." : "Claude finished.";
        }

        /// <summary>
        /// About every frame, from App: the Windows voice's state, the stop words once the person has paused after them, and
        /// the note for Gemini once Claude's answer has been read.
        /// </summary>
        public void Tick(bool speaking)
        {
            LocalSpeaking = speaking;
            var session = live;
            if (session == null || phase != "on") return;
            string words = session.CurrentWords;
            if (words.Length > 0 && words.Length < 40 && TalkLiveStop.Is(words) && session.Clock() - session.LastHeardAt > 1200)
            {
                End(SaidStop, "spoken");
                return;
            }
            var waiting = note;
            if (waiting != null && !speaking && !OutputBusy)
            {
                note = null;
                session.SendNote(waiting);
            }
        }

        /// <summary>
        /// Ends the talk now, from any thread. First the sending stops: its flag, its queues, the connection cut, and Stop
        /// returns only once the sending thread is out, so nothing reaches Google after that. Then the microphone closes, then
        /// the sound. Only then is the runtime told and the indicator taken down (in order after anything already sent), and
        /// only then does Shows go false and Ended clear the ring. `reason` is shown to the person ("" for none). False
        /// when there was no talk (or it was an older one).
        /// </summary>
        public bool End(string reason, string code) { return End(reason, code, -1); }

        bool End(string reason, string code, int g)
        {
            GeminiLive session;
            ILiveMic m;
            IAudioSink s;
            lock (sync)
            {
                if (phase == "off") return false;
                if (g >= 0 && g != generation) return false;
                phase = "off";
                generation++;
                confirmed = false;
                note = null;
                session = live; live = null;
                m = mic; mic = null;
                s = sink; sink = null;
                closing++;
            }
            if (m != null) m.Chunk = null;
            if (session != null) { try { session.Stop(code); } catch (Exception) { } }
            if (m != null) { try { m.Dispose(); } catch (Exception) { } }
            if (s != null) { try { s.Drop(); s.Dispose(); } catch (Exception) { } }
            gate.ForgetPrint();
            string idle;
            try { idle = IdleVoiceState(); } catch (Exception) { idle = "idle"; }
            lane.Post(delegate
            {
                try { api.Overlay("/v1/live/end", new Dictionary<string, object> { { "reason", code ?? "" } }); } catch (ApiException) { }
                try { api.Overlay("/v1/voice", new Dictionary<string, object> { { "state", idle }, { "live", false } }); } catch (ApiException) { }
            });
            lock (sync) closing--;
            Raise(Ended, reason ?? "");
            return true;
        }

        /// <summary>The runtime still shows a talk this overlay does not have (it was restarted): it is let go.</summary>
        public void ClearStale()
        {
            lane.Post(delegate
            {
                if (On) return;
                try { api.Overlay("/v1/live/end", new Dictionary<string, object> { { "reason", "stale" } }); } catch (ApiException) { }
                try { api.Overlay("/v1/voice", new Dictionary<string, object> { { "state", IdleVoiceState() }, { "live", false } }); } catch (ApiException) { }
            });
        }

        /// <summary>The process is going away: the microphone and the connection close at once, without asking the runtime anything.</summary>
        public void Abort()
        {
            GeminiLive session;
            ILiveMic m;
            lock (sync)
            {
                phase = "off";
                generation++;
                session = live; live = null;
                m = mic; mic = null;
            }
            if (session != null) { try { session.Stop("exit"); } catch (Exception) { } }
            if (m != null) { try { m.Dispose(); } catch (Exception) { } }
        }

        /// <summary>Ends any talk, and lets the runtime calls already queued go out (for at most 3 seconds).</summary>
        public void Dispose()
        {
            End("", "exit");
            lane.Finish(3000);
        }

        static void Raise(Action a)
        {
            if (a == null) return;
            try { a(); } catch (Exception) { }
        }

        static void Raise(Action<string> a, string text)
        {
            if (a == null) return;
            try { a(text); } catch (Exception) { }
        }

        static void Raise(Action<string, bool> a, string text, bool flag)
        {
            if (a == null) return;
            try { a(text, flag); } catch (Exception) { }
        }

        static void Raise(Action<string, string> a, string one, string two)
        {
            if (a == null) return;
            try { a(one, two); } catch (Exception) { }
        }
    }
}

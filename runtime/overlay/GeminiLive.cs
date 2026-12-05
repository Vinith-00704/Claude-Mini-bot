// Talk live's line to Google's Gemini Live API: one WebSocket session, opened with what the runtime's POST /v1/live/token
// gave (a short-lived token, or for that one talk the key itself), and closed the moment Stop is called or anything goes
// wrong. It sends only the microphone's 16 kHz audio (Feed), Mini's answers to Gemini's tool calls (Respond) and the two
// words "Claude finished" / "Claude failed" (SendNote); it plays what Gemini says through an IAudioSink, and hands up the
// transcripts and the tool calls. It decides nothing about the person or the PC: the runtime runs every tool.
//
// Privacy, in one place:
// - Audio goes out only while the session is open (Google said setupComplete) and the half-duplex rule allows it: unless
//   the person uses headphones, nothing is sent while Gemini's voice or the Windows voice is playing, nor for a short tail
//   after. The microphone's first second is never sent at all: it only measures the room's noise (the warm-up), and only
//   a second that holds its level counts as a room; while somebody speaks the warm-up goes on (5 s at most), and
//   the first request after it is refused. Audio that
//   is not sent is not kept either, apart from the stretch of the person's speech being heard now, held in memory until
//   voice ID has scored it and then dropped. Nothing is ever written to disk.
// - Voice ID, per piece, over a window (ruling R22): every 3 s piece of every stretch of speech is scored on its own as
//   soon as it is complete. A tool call is a gate decision over the window: everything heard since the last decision,
//   whatever Gemini's turns did meanwhile (no server message touches the window). The caller says "owner" only when the
//   window has pieces, every one is the owner, nothing is still being heard, no noticeable audio went unscored, no late
//   words of a refused decision came in, the connection was not lost, and no other decision came between the call and
//   its own (R23); else "other" or "unsure". Words that come after a decision before anyone has made a sound again are
//   that decision's late words and are dropped; loud audio alone keeps the talk from idling for at most a minute.
// - Stop cuts the sending first and returns only once the sending thread is out: nothing reaches the socket after it.
// - The token or key is used to connect and nowhere else: it is never logged, never put in an exception or a reason, and
//   it is cleared when the talk ends. A key goes in the x-goog-api-key header, never in an address; a token goes in the
//   address's access_token, as Google's Live API documentation says for ephemeral tokens.
// - Every failure becomes one of the plain sentences below. Google's own words (a close reason, an error body) are read
//   only to tell a used-up quota from anything else, and are never shown.
//
// Message formats (Google's Live API reference and WebSocket guide): the first message is {"setup": ...}; audio is
// {"realtimeInput":{"audio":{"data":<base64>,"mimeType":"audio/pcm;rate=16000"}}}; text is {"realtimeInput":{"text":...}};
// a tool answer is {"toolResponse":{"functionResponses":[{"id","name","response":{"result"}}]}}. Gemini sends setupComplete,
// serverContent (modelTurn.parts[].inlineData audio, inputTranscription, outputTranscription, interrupted, turnComplete,
// generationComplete), toolCall.functionCalls[{id,name,args}], toolCallCancellation.ids, goAway.timeLeft and
// sessionResumptionUpdate{newHandle,resumable}.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MiniBot
{
    /// <summary>What the runtime's POST /v1/live/token gave for one talk. The secret is never shown, logged or written.</summary>
    public class LiveToken
    {
        public string Kind = "";
        public string Url = "";
        public string Model = "";
        /// <summary>When the token stops working, in milliseconds since 1970 (the runtime's clock).</summary>
        public long ExpiresAt;
        /// <summary>The setup message's contents, as the runtime made them (the one source of tools and instructions).</summary>
        public Dictionary<string, object> Setup = new Dictionary<string, object>();
        char[] secret = new char[0];

        public bool HasSecret { get { return secret.Length > 0; } }

        /// <summary>
        /// Reads the token route's answer, and takes the secret out of it (the reply is left without it). Null when the
        /// answer is not something a talk can be opened with: no secret, an unknown kind, or an address that is not
        /// wss:// (or ws:// to this PC alone) or that carries a query, a name or a password.
        /// </summary>
        public static LiveToken From(Dictionary<string, object> reply)
        {
            if (reply == null) return null;
            var token = new LiveToken();
            object raw;
            if (reply.TryGetValue("secret", out raw))
            {
                var text = raw as string;
                if (text != null) token.secret = text.ToCharArray();
                reply.Remove("secret");
            }
            token.Kind = Json.Str(reply, "kind");
            token.Url = Json.Str(reply, "url");
            token.Model = Json.Str(reply, "model");
            token.ExpiresAt = Json.Long(reply, "expiresAt", 0);
            token.Setup = Json.Obj(reply, "setup");
            if (!token.HasSecret || (token.Kind != "ephemeral" && token.Kind != "key") || !UsableAddress(token.Url) || token.Setup.Count == 0)
            {
                token.Zero();
                return null;
            }
            return token;
        }

        /// <summary>wss:// anywhere, or ws:// only to this PC (a practice server); never with a query, a fragment, a name or a password.</summary>
        public static bool UsableAddress(string url)
        {
            Uri uri;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0) return false;
            if (uri.Scheme == "wss") return true;
            return uri.Scheme == "ws" && uri.IsLoopback;
        }

        internal string Reveal() { return new string(secret); }

        /// <summary>Clears the secret from memory. The token is no use afterwards.</summary>
        public void Zero()
        {
            Array.Clear(secret, 0, secret.Length);
            secret = new char[0];
        }

        public override string ToString() { return "talk token (" + Kind + ")"; }
    }

    /// <summary>One function call from Gemini.</summary>
    public class LiveCall
    {
        public string Id = "";
        public string Name = "";
        public Dictionary<string, object> Args = new Dictionary<string, object>();
    }

    /// <summary>
    /// What voice ID made of one piece of speech (about 3 s): "owner", "other", "unsure" or "none" (nothing to check against).
    /// An owner piece carries its own vector and whether it was sure enough to be learned; nothing else is kept.
    /// </summary>
    public class StretchVerdict
    {
        public string Who = "unsure";
        public double Score;
        public bool Learnable;
        public double[] Vector;

        public static StretchVerdict Of(string who) { return new StretchVerdict { Who = who }; }
    }

    /// <summary>
    /// The window a gate decision covers: every piece of speech heard since the last decision, with its verdict (unsure when
    /// not scored), and the five things that make the window "unsure" whatever its pieces say.
    /// </summary>
    public class WindowVerdict
    {
        public StretchVerdict[] Pieces = new StretchVerdict[0];
        /// <summary>Speech still being heard, or a piece not yet scored.</summary>
        public bool Unfinished;
        /// <summary>
        /// Audio loud enough to be someone talking that no piece answers for: too quiet for the finder, a knock, or speech
        /// in the talk's first second (never sent, never scored), whose rest, if it ran on, is in this window with its start cut off.
        /// </summary>
        public bool Stray;
        /// <summary>
        /// Words came in after a decision that refused someone's speech, before the first stretch heard after it had ended:
        /// they may be that refused speech's late words.
        /// </summary>
        public bool Tainted;
        /// <summary>The connection was lost or moved since the last decision.</summary>
        public bool Poisoned;
        /// <summary>Another decision was made after this call arrived: its words and window are no longer its own.</summary>
        public bool Stale;

        public bool Clean { get { return !Unfinished && !Stray && !Tainted && !Poisoned && !Stale; } }
    }

    /// <summary>
    /// Finds stretches of speech in 100 ms chunks of 16 kHz audio by loudness against the room's own noise, as the name
    /// listener does: speech begins after 0.2 s of loud (level at least max(6, noise x 2.2 + 2)). Audio at the attention gate
    /// (half that, at least 3) keeps a stretch going, so a quieter voice right after a loud one is in the stretch and scored;
    /// a stretch ends after 0.7 s below the attention gate. It has no longest length: someone who keeps talking loudly (a
    /// person, a TV) stays in one stretch, heard and scored piece by piece for as long as it lasts. Only a stretch that has
    /// had nothing loud for 20 s, kept going by quieter sound alone, is ended there (that sound then counts as stray, and
    /// is learned as the room). Noticeable audio that no stretch takes in is counted (`Strays`): a chunk at the attention
    /// gate that leaves without joining a stretch, and every knock (a stretch with less than 0.3 s of loud, which is
    /// dropped). The room's noise is learned only from audio outside stretches that is not loud: nothing loud, and nothing
    /// in a stretch however long, ever raises it, so no one who talks on becomes "the room". Nothing is written anywhere.
    /// </summary>
    public sealed class SpeechFinder
    {
        public enum Step { Quiet, Began, Inside, Ended, Dropped }

        // ---- Every loudness threshold of the finder, in one place. Levels are Recorder.LevelOf's, 0-100. ----
        /// <summary>The speech gate: a chunk is loud at max(MinLevel, noise x LoudTimes + LoudAbove).</summary>
        const int MinLevel = 6;
        const double LoudTimes = 2.2, LoudAbove = 2;
        /// <summary>The attention gate ("someone may be talking"): this share of the speech gate, and never below MinAttention.</summary>
        const double AttentionShare = 0.5;
        const int MinAttention = 3;
        /// <summary>How fast the room's noise follows quiet audio outside speech (a share each chunk), and the most it can be.</summary>
        const double NoiseStep = 0.03, MaxNoise = 40;
        /// <summary>The room's noise when nothing has been measured (what the name listener starts from).</summary>
        public const int DefaultNoise = 3;
        /// <summary>
        /// The loudest room taken on trust from a first listen (Talk live's first second, or one utterance's quieter fifth).
        /// A louder start is treated as this, so what is above it is noticed until the finder has learned it chunk by chunk.
        /// </summary>
        public const int MaxStartNoise = 12;
        // In chunks of 100 ms: kept before a stretch; loud ones that start it; quiet ones that end it; loud ones a stretch
        // needs not to be a knock; quieter-voice ones after its last loud one that count as stray; and how long a stretch
        // may go on with nothing loud in it before it is ended.
        const int PreRollChunks = 3, StartChunks = 2, EndChunks = 7, MinLoudChunks = 3, QuietVoiceChunks = 3, MaxQuietChunks = 200;
        const int ChunkBytes = 3200;

        class Held { public byte[] Chunk; public bool Notable; }

        readonly Queue<Held> preRoll = new Queue<Held>();
        double noise;
        int loudRun, quietRun, loudCount;
        int quietVoice;                            // chunks at the attention gate since the stretch's last loud one
        int sinceLoud;                             // every chunk since the stretch's last loud one
        bool inSpeech;
        /// <summary>How many chunks of noticeable audio no stretch covered.</summary>
        public int Strays;

        public SpeechFinder() : this(DefaultNoise) { }

        public SpeechFinder(double startNoise) { noise = Math.Max(1, Math.Min(MaxNoise, startNoise)); }

        /// <summary>
        /// The room's noise from a first listen (the levels of its chunks): the level of its quieter fifth, so speech in it
        /// counts for little, and never more than MaxStartNoise.
        /// </summary>
        public static double RoomNoise(List<int> levels)
        {
            if (levels == null || levels.Count == 0) return DefaultNoise;
            var sorted = new List<int>(levels);
            sorted.Sort();
            return Math.Min(MaxStartNoise, sorted[sorted.Count / 5]);
        }

        /// <summary>
        /// The noise Talk live's finder starts from, given the levels of one second of its warm-up, and whether somebody
        /// spoke in that second. The second is judged against its own quietest chunk (at most MaxStartNoise):
        /// - a chunk at that chunk's speech gate or louder: somebody spoke (`spoke`). Nothing of such a second is taken for
        ///   the room: the answer is a silent room's noise (1), which leaves the gates exactly where a silent second does;
        /// - nothing that loud, but a chunk at its attention gate or louder: not a steady room either. The answer is the
        ///   quietest chunk itself, so what stood out in that second is noticed if it goes on;
        /// - nothing stands out: a steady room. The answer is RoomNoise, its quieter fifth.
        /// So talk in the warm-up can never raise the gates, and only a sound that holds one level all through a second is
        /// taken for the room.
        /// </summary>
        public static double StartNoise(List<int> levels, out bool spoke)
        {
            spoke = false;
            if (levels == null || levels.Count == 0) return DefaultNoise;
            int quietest = int.MaxValue, loudest = 0;
            foreach (int level in levels)
            {
                if (level < quietest) quietest = level;
                if (level > loudest) loudest = level;
            }
            double floor = Math.Max(1, Math.Min(MaxStartNoise, quietest));
            double speechGate = Math.Max(MinLevel, floor * LoudTimes + LoudAbove);
            if (loudest >= speechGate) { spoke = true; return 1; }
            if (loudest >= Math.Max(MinAttention, speechGate * AttentionShare)) return floor;
            return RoomNoise(levels);
        }

        public bool InSpeech { get { return inSpeech; } }
        /// <summary>The quiet chunks (below the attention gate) at the end of the stretch that just ended.</summary>
        public int TailQuiet { get; private set; }
        /// <summary>The last chunk was at the attention gate or louder (someone may be talking).</summary>
        public bool Noticed { get; private set; }

        /// <summary>
        /// Takes one chunk. On Began, `began` is the stretch so far (the chunks just before it and this one); on Inside the
        /// chunk is part of the stretch; on Ended the stretch is over (its last TailQuiet chunks were quiet); on Dropped it was a
        /// knock. `loud` says whether this chunk was loud.
        /// </summary>
        public Step Feed(byte[] chunk, out List<byte[]> began, out bool loud)
        {
            began = null;
            int level = Recorder.LevelOf(chunk);
            double threshold = Math.Max(MinLevel, noise * LoudTimes + LoudAbove);
            loud = level >= threshold;
            bool attentive = level >= Math.Max(MinAttention, threshold * AttentionShare);
            Noticed = loud || attentive;
            if (!inSpeech)
            {
                // The room is learned from what is not loud. A loud chunk is someone or something making a sound: it starts
                // a stretch or counts as stray, and never moves the noise (so the gates never rise to hide who follows it).
                if (!loud) noise = Math.Min(MaxNoise, noise * (1 - NoiseStep) + level * NoiseStep);
                preRoll.Enqueue(new Held { Chunk = chunk, Notable = attentive });
                while (preRoll.Count > PreRollChunks) { if (preRoll.Dequeue().Notable) Strays++; }
                loudRun = loud ? loudRun + 1 : 0;
                if (loudRun < StartChunks) return Step.Quiet;
                quietVoice = sinceLoud = 0;
                inSpeech = true;
                quietRun = 0;
                loudCount = loudRun;
                began = new List<byte[]>();
                foreach (var h in preRoll) began.Add(h.Chunk);
                preRoll.Clear();
                return Step.Began;
            }
            if (loud) { quietRun = 0; loudCount++; quietVoice = sinceLoud = 0; }
            else
            {
                sinceLoud++;
                if (attentive) { quietRun = 0; quietVoice++; }   // a quieter voice still talking: it stays in the stretch, scored
                else quietRun++;
            }
            if (quietRun >= EndChunks) return Finish();
            // Nothing loud for 20 s, and quieter sound alone keeping the stretch going: it ends here (as stray, by the rule in
            // Finish), and that sound is learned as the room from now on. Loud talk, however long, never ends a stretch: the
            // gates stay where they were, and whoever keeps talking keeps being heard and scored, piece by piece.
            if (sinceLoud >= MaxQuietChunks) return Finish();
            return Step.Inside;
        }

        /// <summary>Ends the stretch now (the microphone is held back, or the audio has run out).</summary>
        public Step Cut()
        {
            foreach (var h in preRoll) if (h.Notable) Strays++;
            preRoll.Clear();
            loudRun = 0;
            if (!inSpeech) return Step.Quiet;
            return Finish();
        }

        Step Finish()
        {
            bool knock = loudCount < MinLoudChunks;
            // A knock is not scored: if it was someone saying a short word, nobody checked it.
            if (knock) Strays++;
            // A quieter voice of 0.3 s or more after the stretch's last loud chunk is too little and too quiet to tell from the
            // loud speech it is scored with: it counts as stray. (A voice fading out takes a chunk or two, not three.)
            else if (quietVoice >= QuietVoiceChunks) Strays++;
            TailQuiet = quietRun;
            inSpeech = false;
            loudRun = quietRun = loudCount = quietVoice = sinceLoud = 0;
            return knock ? Step.Dropped : Step.Ended;
        }

        /// <summary>
        /// The stretches of speech in a recording (one utterance), each on its own, in order; `stray` is true when some of its
        /// noticeable audio is in no stretch. The room's noise is taken from the recording's quieter fifth first (RoomNoise:
        /// never more than MaxStartNoise, so a voice or a TV that talks all through it is not taken for the room).
        /// </summary>
        public static List<byte[]> Split(byte[] pcm, out bool stray)
        {
            stray = false;
            var found = new List<byte[]>();
            if (pcm == null) return found;
            var chunks = new List<byte[]>();
            for (int at = 0; at + ChunkBytes <= pcm.Length; at += ChunkBytes)
            {
                var chunk = new byte[ChunkBytes];
                Buffer.BlockCopy(pcm, at, chunk, 0, ChunkBytes);
                chunks.Add(chunk);
            }
            if (chunks.Count == 0) return found;
            var levels = new List<int>();
            foreach (var c in chunks) levels.Add(Recorder.LevelOf(c));
            var finder = new SpeechFinder(RoomNoise(levels));
            List<byte[]> current = null;
            foreach (var c in chunks)
            {
                List<byte[]> began;
                bool loud;
                var step = finder.Feed(c, out began, out loud);
                if (step == Step.Began) current = began;
                else if (step == Step.Inside && current != null) current.Add(c);
                else if (step == Step.Ended && current != null) { current.Add(c); found.Add(Join(current, finder.TailQuiet)); current = null; }
                else if (step == Step.Dropped) current = null;
            }
            if (finder.Cut() == Step.Ended && current != null) found.Add(Join(current, finder.TailQuiet));
            stray = finder.Strays > 0;
            return found;
        }

        static byte[] Join(List<byte[]> chunks, int tailQuiet)
        {
            using (var all = new MemoryStream())
            {
                for (int i = 0; i < chunks.Count - tailQuiet; i++) all.Write(chunks[i], 0, chunks[i].Length);
                return all.ToArray();
            }
        }
    }

    /// <summary>One stretch of speech as it is heard: its audio not yet in a piece, and its last 3 s (for a short last piece).</summary>
    class Run
    {
        /// <summary>How many decisions had been made when it began.</summary>
        public int Since;
        /// <summary>It began right after a first second in which somebody spoke: it is the rest of that speech, its start never sent.</summary>
        public bool Cut;
        public readonly List<byte[]> Pending = new List<byte[]>();
        public readonly List<byte[]> Recent = new List<byte[]>();
        public int Pieces;
        public bool Finished;
    }

    /// <summary>One piece (about 3 s) of a stretch, and voice ID's verdict on it (null until it is scored).</summary>
    class Piece
    {
        public Run Of;
        public StretchVerdict Verdict;
    }

    public class GeminiLive : IDisposable
    {
        // ---- the limits ----
        /// <summary>Nobody has spoken for this long: the talk ends.</summary>
        public const long IdleMs = 10 * 60 * 1000;
        /// <summary>The connection has been gone for this long and could not be made again: the talk ends.</summary>
        public const long NetworkDownMs = 5000;
        /// <summary>After Gemini's or the Windows voice stops, the microphone stays held back this long (echo).</summary>
        public const long TailMs = 400;
        const int ConnectMs = 5000;
        const int SendMs = 5000;
        const int MaxAudioQueue = 20;              // 2 s of microphone waiting to go; older is dropped, never piled up
        const int MaxControlQueue = 64;
        const int MaxMessageBytes = 8 * 1024 * 1024;
        const int MaxReconnects = 24;              // goAway about every 10 minutes: hours of talk, never a storm
        const long SetupMs = 15000;                // a session that is not set up by then is not coming
        // Voice ID's window, in one place (the loudness gates are SpeechFinder's constants; the scores are VoiceId's).
        const int CallWaitMs = 1500;               // how long a tool call waits for the speech and words of its window to settle
        const int WordsQuietMs = 500;              // the words have settled when none came for this long
        const int PieceChunks = 30;                // a piece of speech for voice ID: 3 s
        const long AudioSpeechCapMs = 60 * 1000;   // loud audio alone counts as somebody speaking for at most this long
        /// <summary>
        /// The warm-up: the microphone's first second (this many chunks) only measures the room. It is never sent to Gemini
        /// and never judged. If somebody speaks in it, the warm-up goes on until a whole second has passed with no speech.
        /// </summary>
        public const int WarmUpChunks = 10;
        /// <summary>The longest a warm-up waits for a second with no speech. After that the talk starts as in a silent room.</summary>
        public const int WarmUpMaxChunks = 50;
        /// <summary>
        /// After a warm-up in which somebody spoke, a stretch that begins within this many chunks is taken for the rest of
        /// that speech (said after a pause): its start was never sent, so a window holding it is unsure.
        /// </summary>
        const int CutStartChunks = 15;
        /// <summary>
        /// How long after a decision that refused someone's speech its late words may still be coming: a decision made
        /// unsure by such words alone keeps the watch for them only inside this time.
        /// </summary>
        const long LateWordsMs = 5000;

        // ---- why it ended (shown to the person as they are) ----
        public const string EndIdle = "Nobody spoke for 10 minutes, so Talk live is off.";
        public const string EndNetwork = "The network dropped, so Talk live is off.";
        public const string EndQuota = "Gemini's free limit is used up for now, so Talk live is off.";
        public const string EndRefused = "Gemini refused the talk, so Talk live is off.";
        public const string EndClosed = "Gemini ended the talk, so Talk live is off.";
        public const string EndGarbled = "Gemini sent something I couldn't read, so Talk live is off.";
        public const string EndBroken = "Talk live stopped because something went wrong.";

        // ---- what it hands up (raised on its own threads: a window must marshal) ----
        /// <summary>The session is open for the first time: the microphone may start.</summary>
        public event Action Opened;
        /// <summary>A piece of what the person said, as Gemini's transcription has it.</summary>
        public event Action<string> Heard;
        /// <summary>A piece of what Gemini says, as its transcription has it.</summary>
        public event Action<string> Said;
        /// <summary>Gemini's turn is over (or was cut short): the next words start a new exchange. Carries the person's whole words of the turn.</summary>
        public event Action<string> TurnEnded;
        /// <summary>The person talked over Gemini: what was queued to play is gone.</summary>
        public event Action Interrupted;
        /// <summary>
        /// Gemini wants tools run. Raised on a pool thread, one call message at a time, with the person's words of the last
        /// turn and the window: voice ID's verdict on every piece of speech heard since the last decision (an empty list: no
        /// speech was caught), and what makes it unsure. Each call is answered with Respond.
        /// </summary>
        public event Action<LiveCall[], string, WindowVerdict> ToolCalled;
        /// <summary>Voice ID for one piece of speech (about 3 s), run on a pool thread (null: every piece is "none").</summary>
        public Func<byte[], StretchVerdict> Score;
        /// <summary>The talk is over, for the reason given (one of the End sentences). Raised once, after everything is closed.</summary>
        public event Action<string> Failed;

        /// <summary>A fresh token when the one in hand is spent or near its end (null when none can be had).</summary>
        public Func<LiveToken> Renew;
        /// <summary>Milliseconds, steadily rising (a test may set its own).</summary>
        public Func<long> Clock = DefaultClock;
        /// <summary>Whether this PC has a network (a test may set its own).</summary>
        public Func<bool> NetworkUp = DefaultNetworkUp;
        /// <summary>Where Gemini's voice goes.</summary>
        public IAudioSink Output;
        /// <summary>The Windows voice is reading something now (Claude's answer): the microphone is held back, as for Gemini's voice.</summary>
        public volatile bool LocalSpeaking;

        readonly object gate = new object();       // the queues and the socket in use
        readonly object words = new object();      // the person's words and speech of the turn
        readonly Queue<string> audioQueue = new Queue<string>();
        readonly Queue<string> controlQueue = new Queue<string>();
        readonly HashSet<string> cancelled = new HashSet<string>();
        LiveToken token;
        string model = "";
        volatile bool headphones;
        volatile bool open;
        volatile bool stopping;
        int ended;                                 // 1 once Stop or a failure has run
        ClientWebSocket socket;
        CancellationTokenSource cancel = new CancellationTokenSource();
        Thread session, sender;
        string handle;                             // session resumption
        bool tokenRefused;
        long lastSpeechAt, lastBusyAt = long.MinValue / 2, lastHeardAt, netDownSince = -1, lastWatch, lastNetCheck = long.MinValue / 2, startedAt;
        readonly StringBuilder userWords = new StringBuilder();   // the words for Claude (late words of a decision dropped)
        // Every word heard in the turn, late or not: only for the stop words ("stop talking"), which lower and never act.
        readonly StringBuilder heardWords = new StringBuilder();
        bool heardOver = true;
        bool turnOver = true;
        int turnSerial;                            // moves on each time the words start a new turn
        // Voice ID: the window since the last gate decision. Server messages never touch it (ruling R22).
        // The microphone's first second (WarmUpChunks) is the warm-up: it is not sent to Gemini, so nothing in it can be
        // acted on, and it is not judged. Only a second in which nobody speaks ends it, and only a second that holds one
        // level is taken for the room (SpeechFinder.StartNoise, at most MaxStartNoise). While somebody speaks the warm-up
        // goes on, still sending nothing (WarmUpMaxChunks at most; then the talk starts as in a silent room).
        // What is asked after a warm-up with speech in it may be the rest of that speech, its start never sent: the
        // first window is unsure, and so is any window holding a stretch that began straight after it. From the first
        // chunk that is sent, everything noticeable is scored or stray.
        SpeechFinder finder = new SpeechFinder();
        List<int> warmUp = new List<int>();        // the levels of the warm-up's last second; null once it is over
        int warmChunks;                            // how many chunks the warm-up has taken
        bool warmSpoke;                            // somebody spoke during it
        int cutStart;                              // chunks left in which a stretch that begins is the rest of first-second speech
        bool startsCut;                            // the stretch beginning on this chunk is that one
        readonly List<Piece> window = new List<Piece>();
        Run current;                               // the stretch being heard now
        int strays;                                // the finder's stray count already taken into the window
        bool stray, tainted, poisoned;             // what makes the window unsure (see WindowVerdict)
        bool unsent;                               // the window follows speech that was never sent (the warm-up's): unsure too
        int decisions;                             // gate decisions made so far: a call decided after another came is stale
        bool suspect;                              // the last decision refused someone's speech, and no stretch since has ended
        long refusedSpeechAt = long.MinValue / 2;  // when a decision last refused speech it had heard (for LateWordsMs)
        bool awaitingOnset = true;                 // no one has made a sound since the last decision: words now are late ones
        long audioSpeechSince = -1;                // when loud audio began counting as speech with no transcript since
        readonly object calling = new object();    // one tool-call message decided at a time

        /// <summary>How many microphone chunks went to Gemini, and how many were held back (for checking the rules).</summary>
        public int SentChunks, HeldChunks;

        static GeminiLive()
        {
            // TLS 1.2 (3072) for wss:// on .NET Framework, whatever the machine's default is.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
        }

        static long DefaultClock() { return (long)Native.GetTickCount64(); }

        static bool DefaultNetworkUp()
        {
            try { return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable(); }
            catch (Exception) { return true; }
        }

        public bool IsOpen { get { return open && !stopping; } }
        public long LastSpeechAt { get { return Interlocked.Read(ref lastSpeechAt); } }
        public long LastHeardAt { get { return Interlocked.Read(ref lastHeardAt); } }

        /// <summary>The person's words in the turn now (or the last one), as Gemini heard them so far.</summary>
        public string CurrentWords { get { lock (words) return heardWords.ToString().Trim(); } }

        /// <summary>
        /// Opens the session on threads of its own and returns at once. `token` is used and then cleared; `model` fills in the
        /// setup's model if the runtime left it out; `headphones` lets the person talk over Gemini (no half-duplex).
        /// </summary>
        public void Start(LiveToken token, string model, bool headphones)
        {
            if (token == null) throw new ArgumentNullException("token");
            this.token = token;
            this.model = model ?? "";
            this.headphones = headphones;
            long now = Clock();
            lastSpeechAt = now;
            lastWatch = now;
            startedAt = now;
            session = new Thread(Run) { IsBackground = true, Name = "Talk live session" };
            sender = new Thread(Send) { IsBackground = true, Name = "Talk live sending" };
            session.Start();
            sender.Start();
        }

        /// <summary>
        /// Ends the talk now: the sending stops (its flag, its queues), the connection is cut, and only once the sending thread
        /// has confirmed it is out (at most 2 s) does this return. Not one chunk reaches the socket after it has returned. Queued
        /// sound is dropped and the token cleared. Never raises Failed.
        /// </summary>
        public void Stop(string reason)
        {
            Close();
            WaitForSender();
        }

        public void Dispose() { Stop("dispose"); }

        /// <summary>Closes everything once. True for the call that did it.</summary>
        bool Close()
        {
            if (Interlocked.Exchange(ref ended, 1) != 0) return false;
            ClientWebSocket s;
            lock (gate)
            {
                // The flag the sender checks before every send, under the same lock it takes the next message under.
                stopping = true;
                open = false;
                audioQueue.Clear();
                controlQueue.Clear();
                s = socket;
                socket = null;
                Monitor.PulseAll(gate);
            }
            try { cancel.Cancel(); } catch (Exception) { }
            // Abort, not a polite close: a send already under way fails, and nothing more goes out.
            if (s != null) { try { s.Abort(); s.Dispose(); } catch (Exception) { } }
            if (Output != null) { try { Output.Drop(); } catch (Exception) { } }
            lock (words)
            {
                window.Clear();
                current = null;
                userWords.Length = 0;
                heardWords.Length = 0;
                Monitor.PulseAll(words);
            }
            if (token != null) token.Zero();
            return true;
        }

        /// <summary>Waits (at most 2 s) until the sending thread has left its loop. Not from that thread itself.</summary>
        void WaitForSender()
        {
            var t = sender;
            if (t != null && t != Thread.CurrentThread) t.Join(2000);
        }

        /// <summary>True once Stop has returned or the sending thread has gone: nothing can be sent any more.</summary>
        public bool SenderStopped
        {
            get { var t = sender; return stopping && (t == null || !t.IsAlive); }
        }

        void Fail(string reason)
        {
            if (!Close()) return;
            var failed = Failed;
            if (failed != null) { try { failed(reason); } catch (Exception) { } }
        }

        // ---- the microphone ----

        /// <summary>Whether the microphone is held back now (half-duplex): Gemini's or the Windows voice is playing, or just was.</summary>
        public bool HeldBack(long now)
        {
            if (headphones) return false;
            bool busy = LocalSpeaking || (Output != null && Output.Busy);
            if (busy) lastBusyAt = now;
            return busy || now - lastBusyAt < TailMs;
        }

        /// <summary>
        /// Takes in 100 ms of the microphone (16 kHz mono 16-bit), from the microphone's thread. It goes to Gemini only while
        /// the session is open and nothing holds it back, and never during the warm-up (the first second that could have
        /// gone); otherwise it is dropped on the spot.
        /// </summary>
        public void Feed(byte[] chunk)
        {
            if (stopping || chunk == null || chunk.Length == 0) return;
            long now = Clock();
            if (HeldBack(now))
            {
                Interlocked.Increment(ref HeldChunks);
                // A stretch being heard ends here: it is scored with what it had.
                lock (words) Apply(finder.Cut(), null, null, now);
                return;
            }
            if (WarmingUp(chunk))
            {
                Interlocked.Increment(ref HeldChunks);
                return;
            }
            Listen(chunk, now);
            if (!open) return;
            string message = "{\"realtimeInput\":{\"audio\":{\"data\":\"" + Convert.ToBase64String(chunk) + "\",\"mimeType\":\"audio/pcm;rate=16000\"}}}";
            lock (gate)
            {
                if (stopping) return;
                audioQueue.Enqueue(message);
                while (audioQueue.Count > MaxAudioQueue) audioQueue.Dequeue();
                Monitor.Pulse(gate);
            }
            Interlocked.Increment(ref SentChunks);
        }

        /// <summary>
        /// The warm-up: the first chunks the microphone gives that could have gone to Gemini, until the last WarmUpChunks of
        /// them (one second) hold no speech. That second measures the room (SpeechFinder.StartNoise) for the finder to
        /// start from. True while it lasts: the caller drops the chunk, so it is neither sent nor judged, and whatever was
        /// said in it reaches no one. After a warm-up with speech in it the first window is unsure, and what is said
        /// straight after it is marked as cut. If speech never stops (WarmUpMaxChunks), the talk starts as in a silent room.
        /// </summary>
        bool WarmingUp(byte[] chunk)
        {
            lock (words)
            {
                if (warmUp == null) return false;
                warmUp.Add(Recorder.LevelOf(chunk));
                warmChunks++;
                if (warmUp.Count > WarmUpChunks) warmUp.RemoveAt(0);
                if (warmUp.Count < WarmUpChunks) return true;
                bool spoke;
                double noise = SpeechFinder.StartNoise(warmUp, out spoke);
                if (spoke)
                {
                    // Somebody is talking: this second is no room, and nothing of it is taken for one. Wait for a second
                    // without speech, sending nothing meanwhile.
                    warmSpoke = true;
                    if (warmChunks < WarmUpMaxChunks) return true;
                }
                finder = new SpeechFinder(noise);
                strays = 0;
                warmUp = null;
                // Somebody spoke before anything was sent: what is asked next may be the rest of it, its start heard by no
                // one. The first window is unsure (the first request is refused), and a stretch that begins now is marked.
                if (warmSpoke) { unsent = true; cutStart = CutStartChunks; }
                return true;
            }
        }

        /// <summary>
        /// Finds the person's speech by loudness (SpeechFinder): it says when somebody last spoke, and every piece of speech
        /// (about 3 s of a stretch) is scored by voice ID as soon as it is complete, its verdict kept in the window until a gate
        /// decision counts it. Noticeable audio that no stretch covers marks the window "stray". The audio itself is held only
        /// until its piece is scored (in memory), then dropped.
        /// </summary>
        void Listen(byte[] chunk, long now)
        {
            lock (words)
            {
                List<byte[]> began;
                bool loud;
                var step = finder.Feed(chunk, out began, out loud);
                // Straight after a first second in which somebody spoke, the first stretch to begin is the rest of that speech.
                startsCut = cutStart > 0 && step == SpeechFinder.Step.Began;
                cutStart = startsCut ? 0 : Math.Max(0, cutStart - 1);
                if (loud && finder.InSpeech) AudioSpoke(now);
                // Someone made a sound: words from here on belong to this window.
                if (finder.Noticed) awaitingOnset = false;
                Apply(step, began, chunk, now);
            }
        }

        /// <summary>What a step of the speech finder means for the window. Under the `words` lock.</summary>
        void Apply(SpeechFinder.Step step, List<byte[]> began, byte[] chunk, long now)
        {
            if (step == SpeechFinder.Step.Began)
            {
                current = new Run { Since = decisions, Cut = startsCut };
                startsCut = false;
                foreach (var c in began) Take(current, c);
                AudioSpoke(now);
            }
            else if (step == SpeechFinder.Step.Inside && current != null) Take(current, chunk);
            else if (step == SpeechFinder.Step.Ended && current != null)
            {
                if (chunk != null) Take(current, chunk);
                // The first stretch heard after a refusing decision has ended: words from now on are not that speech's late ones.
                if (current.Since == decisions) suspect = false;
                Finish(current, finder.TailQuiet);
                current = null;
            }
            else if (step == SpeechFinder.Step.Dropped && current != null)
            {
                // A knock: nothing of it is scored, and the finder has counted it as stray.
                current.Finished = true;
                current = null;
            }
            if (finder.Strays != strays) { strays = finder.Strays; stray = true; }
            Monitor.PulseAll(words);
        }

        /// <summary>
        /// Loud audio counts as somebody speaking for the 10-minute idle end, but for at most a minute with no transcript from
        /// Gemini: a room that stays loud (a fan, a TV) cannot hold a talk open.
        /// </summary>
        void AudioSpoke(long now)
        {
            long since = Interlocked.Read(ref audioSpeechSince);
            if (since < 0) { Interlocked.Exchange(ref audioSpeechSince, now); since = now; }
            if (now - since <= AudioSpeechCapMs) Interlocked.Exchange(ref lastSpeechAt, now);
        }

        /// <summary>One more chunk of the stretch being heard; every 3 s of it becomes a piece, scored at once.</summary>
        void Take(Run run, byte[] chunk)
        {
            run.Pending.Add(chunk);
            run.Recent.Add(chunk);
            if (run.Recent.Count > PieceChunks) run.Recent.RemoveAt(0);
            if (run.Pending.Count >= PieceChunks)
            {
                Judge(run, run.Pending);
                run.Pending.Clear();
            }
        }

        /// <summary>
        /// The stretch has ended: what is left becomes the last piece. Under 1.5 s left after earlier pieces, the last piece
        /// is the stretch's last 3 s instead, so every part of the stretch is in a piece long enough to judge.
        /// </summary>
        void Finish(Run run, int tailQuiet)
        {
            int left = Math.Max(0, run.Pending.Count - tailQuiet);
            if (left > 0)
            {
                if (left >= PieceChunks / 2 || run.Pieces == 0) Judge(run, run.Pending.GetRange(0, left));
                else Judge(run, run.Recent.GetRange(0, Math.Max(0, run.Recent.Count - tailQuiet)));
            }
            run.Pending.Clear();
            run.Recent.Clear();
            run.Finished = true;
        }

        /// <summary>Puts a piece in the window (unscored) and scores it on a pool thread.</summary>
        void Judge(Run run, List<byte[]> chunks)
        {
            var piece = new Piece { Of = run };
            run.Pieces++;
            window.Add(piece);
            byte[] audio;
            using (var all = new MemoryStream())
            {
                foreach (var c in chunks) all.Write(c, 0, c.Length);
                audio = all.ToArray();
            }
            var score = Score;
            if (score == null) { piece.Verdict = StretchVerdict.Of(VoiceGate.None); return; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                StretchVerdict verdict;
                try { verdict = stopping ? null : score(audio); }
                catch (Exception) { verdict = null; }
                lock (words)
                {
                    piece.Verdict = verdict ?? StretchVerdict.Of(VoiceGate.Unsure);
                    Monitor.PulseAll(words);
                }
            });
        }

        // ---- what goes to Gemini besides audio ----

        /// <summary>Answers one of Gemini's function calls with the runtime's result (never anything a local tool showed).</summary>
        public void Respond(string id, string name, string result)
        {
            lock (gate) { if (cancelled.Contains(id ?? "")) return; }
            var call = new Dictionary<string, object> { { "name", name ?? "" }, { "response", new Dictionary<string, object> { { "result", result ?? "" } } } };
            if (!string.IsNullOrEmpty(id)) call["id"] = id;
            var message = new Dictionary<string, object> { { "toolResponse", new Dictionary<string, object> { { "functionResponses", new object[] { call } } } } };
            Control(Json.Write(message));
        }

        /// <summary>A short line of text for Gemini: only ever "Claude finished." or "Claude failed.".</summary>
        public void SendNote(string text)
        {
            var message = new Dictionary<string, object> { { "realtimeInput", new Dictionary<string, object> { { "text", text ?? "" } } } };
            Control(Json.Write(message));
        }

        void Control(string message)
        {
            lock (gate)
            {
                if (stopping || controlQueue.Count >= MaxControlQueue) return;
                controlQueue.Enqueue(message);
                Monitor.Pulse(gate);
            }
        }

        // ---- the sending thread: one message at a time, and the watch on idleness and the network ----

        void Send()
        {
            try
            {
                while (!stopping)
                {
                    string next = null;
                    ClientWebSocket s = null;
                    lock (gate)
                    {
                        if (open && socket != null)
                        {
                            if (controlQueue.Count > 0) next = controlQueue.Dequeue();
                            else if (audioQueue.Count > 0) next = audioQueue.Dequeue();
                            s = socket;
                        }
                        if (next == null) Monitor.Wait(gate, 100);
                    }
                    Watch();
                    if (next == null || stopping) continue;
                    if (!SendNow(s, next))
                    {
                        // A send that does not finish is a connection that has gone: cut it, and the session thread takes over.
                        try { s.Abort(); } catch (Exception) { }
                    }
                }
            }
            catch (Exception) { Fail(EndBroken); }
        }

        bool SendNow(ClientWebSocket s, string message)
        {
            if (s == null) return false;
            try
            {
                var bytes = Encoding.UTF8.GetBytes(message);
                var task = s.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancel.Token);
                return task.Wait(SendMs) && !task.IsFaulted && !task.IsCanceled;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Ends the talk when nobody has spoken for 10 minutes, or the PC has had no network for more than 5 seconds.</summary>
        void Watch()
        {
            long now = Clock();
            if (now - lastWatch < 250) return;
            lastWatch = now;
            if (now - LastSpeechAt > IdleMs) { Fail(EndIdle); return; }
            // A session Google never sets up is not left showing "starting" for ten minutes.
            if (!everOpen && now - startedAt > SetupMs) { Fail(EndNetwork); return; }
            if (now - lastNetCheck < 1000) return;
            lastNetCheck = now;
            if (NetworkUp()) { netDownSince = -1; return; }
            if (netDownSince < 0) netDownSince = now;
            else if (now - netDownSince > NetworkDownMs) Fail(EndNetwork);
        }

        // ---- the session thread: connect, set up, read, and come back after goAway ----

        enum Outcome { Stopped, GoAway, Closed, Quota, Broken, Garbled }

        void Run()
        {
            int reconnects = 0, failures = 0, refusals = 0;
            long downSince = -1;
            bool first = true;
            try
            {
                while (!stopping)
                {
                    // A token that is spent (a new session without a resumption handle), refused or near its end is renewed first.
                    if (!first && token.Kind == "ephemeral" && (handle == null || tokenRefused || NearExpiry()))
                    {
                        var fresh = Renew != null ? Renew() : null;
                        if (fresh == null) { Fail(stopping ? EndBroken : EndRefused); return; }
                        if (stopping) { fresh.Zero(); return; }
                        token.Zero();
                        token = fresh;
                        tokenRefused = false;
                    }
                    string why;
                    var s = Connect(out why);
                    if (stopping) { if (s != null) { try { s.Abort(); s.Dispose(); } catch (Exception) { } } return; }
                    if (s == null)
                    {
                        if (why == "quota") { Fail(EndQuota); return; }
                        if (why == "refused")
                        {
                            // A refused token gets one more try with a fresh one; a refused key, or a second refusal, ends it.
                            if (token.Kind != "ephemeral" || Renew == null || ++refusals > 1) { Fail(EndRefused); return; }
                            tokenRefused = true;
                            first = false;
                            continue;
                        }
                        if (!Retry(ref failures, ref downSince)) { Fail(EndNetwork); return; }
                        continue;
                    }
                    lock (gate) { socket = s; }
                    reached = false;
                    var outcome = Session(s);
                    lock (gate) { if (socket == s) socket = null; open = false; }
                    try { s.Abort(); s.Dispose(); } catch (Exception) { }
                    if (stopping || outcome == Outcome.Stopped) return;
                    if (outcome == Outcome.Quota) { Fail(EndQuota); return; }
                    if (outcome == Outcome.Garbled) { Fail(EndGarbled); return; }
                    if (!everOpen) { Fail(outcome == Outcome.Broken ? EndNetwork : EndRefused); return; }
                    first = false;
                    if (outcome == Outcome.Closed && handle == null) { Fail(EndClosed); return; }
                    if (++reconnects > MaxReconnects) { Fail(EndClosed); return; }
                    // The connection is gone (Google moves sessions about every ten minutes, or the network blinked): back with
                    // the same talk through its resumption handle. What the microphone heard meanwhile was not kept.
                    lock (gate) audioQueue.Clear();
                    // A lost or moved connection poisons the window: the next decision is unsure, then it starts clean.
                    lock (words) { poisoned = true; Monitor.PulseAll(words); }
                    if (reached && outcome == Outcome.GoAway) { failures = 0; downSince = -1; }
                    // A connection that went before it was set up again counts as a failed try: a pause, and at most 5 s of them.
                    else if (!Retry(ref failures, ref downSince)) { Fail(outcome == Outcome.Broken ? EndNetwork : EndClosed); return; }
                }
            }
            catch (Exception) { Fail(EndBroken); }
            finally
            {
                if (stopping && token != null) token.Zero();
            }
        }

        /// <summary>One more try after a pause, unless that makes more than four in a row or 5 s without a connection.</summary>
        bool Retry(ref int failures, ref long downSince)
        {
            long now = Clock();
            if (downSince < 0) downSince = now;
            if (++failures > 4 || now - downSince > NetworkDownMs) return false;
            Pause(Math.Min(1500, 300 * failures));
            return !stopping;
        }

        bool everOpen;
        volatile bool reached;     // this connection got as far as setupComplete

        bool NearExpiry()
        {
            if (token.ExpiresAt <= 0) return false;
            return Helpers.NowMs() > token.ExpiresAt - 60 * 1000;
        }

        void Pause(int ms)
        {
            lock (gate) { if (!stopping) Monitor.Wait(gate, ms); }
        }

        /// <summary>One connection attempt. Null when it failed, and `why` says how: "network", "refused" or "quota".</summary>
        ClientWebSocket Connect(out string why)
        {
            why = "network";
            var s = new ClientWebSocket();
            try
            {
                s.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                string address = token.Url;
                if (token.Kind == "ephemeral") address += "?access_token=" + Uri.EscapeDataString(token.Reveal());
                else s.Options.SetRequestHeader("x-goog-api-key", token.Reveal());
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token))
                {
                    limit.CancelAfter(ConnectMs);
                    s.ConnectAsync(new Uri(address), limit.Token).Wait();
                }
                if (s.State != WebSocketState.Open) { s.Abort(); s.Dispose(); return null; }
                return s;
            }
            catch (Exception e)
            {
                why = Classify(e);
                try { s.Abort(); s.Dispose(); } catch (Exception) { }
                return null;
            }
        }

        /// <summary>How a connection attempt failed, from the exception's kind alone (its words are never used).</summary>
        static string Classify(Exception e)
        {
            var x = e;
            while (x != null)
            {
                var agg = x as AggregateException;
                if (agg != null) { x = agg.InnerExceptions.Count > 0 ? agg.InnerExceptions[0] : null; continue; }
                var web = x as WebException;
                if (web != null)
                {
                    if (web.Status == WebExceptionStatus.ProtocolError)
                    {
                        var response = web.Response as HttpWebResponse;
                        int code = response != null ? (int)response.StatusCode : 0;
                        if (code == 429) return "quota";
                        if (code >= 500) return "network";
                        return "refused";
                    }
                    if (web.Status == WebExceptionStatus.TrustFailure || web.Status == WebExceptionStatus.SecureChannelFailure) return "refused";
                    return "network";
                }
                x = x.InnerException;
            }
            return "network";
        }

        Outcome Session(ClientWebSocket s)
        {
            // The setup the runtime made, as it is; only the resumption handle of this same talk is added when coming back.
            var setup = new Dictionary<string, object>(token.Setup);
            if (!setup.ContainsKey("model") && model.Length > 0) setup["model"] = "models/" + model;
            if (handle != null) setup["sessionResumption"] = new Dictionary<string, object> { { "handle", handle } };
            if (!SendNow(s, Json.Write(new Dictionary<string, object> { { "setup", setup } })))
                return stopping ? Outcome.Stopped : Outcome.Broken;

            var buffer = new byte[64 * 1024];
            var message = new MemoryStream();
            while (!stopping)
            {
                WebSocketReceiveResult r;
                try { r = s.ReceiveAsync(new ArraySegment<byte>(buffer), cancel.Token).GetAwaiter().GetResult(); }
                catch (Exception) { return stopping ? Outcome.Stopped : Outcome.Broken; }
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    string about = (r.CloseStatusDescription ?? "").ToLowerInvariant();
                    bool quota = about.Contains("quota") || about.Contains("resource_exhausted") || about.Contains("exceeded") || about.Contains("rate limit");
                    return quota ? Outcome.Quota : Outcome.Closed;
                }
                message.Write(buffer, 0, r.Count);
                if (message.Length > MaxMessageBytes) return Outcome.Garbled;
                if (!r.EndOfMessage) continue;
                Dictionary<string, object> m;
                try { m = Json.Parse(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)); }
                catch (Exception) { return Outcome.Garbled; }
                message.SetLength(0);
                if (Handle(m)) return Outcome.GoAway;
            }
            return Outcome.Stopped;
        }

        /// <summary>One message from Gemini. True when it says the connection is about to go (goAway).</summary>
        bool Handle(Dictionary<string, object> m)
        {
            if (m.ContainsKey("setupComplete"))
            {
                reached = true;
                open = true;
                lock (gate) Monitor.PulseAll(gate);
                if (!everOpen)
                {
                    everOpen = true;
                    Raise(Opened);
                }
            }
            var update = Json.Obj(m, "sessionResumptionUpdate");
            if (Json.Bool(update, "resumable") && Json.Str(update, "newHandle").Length > 0) handle = Json.Str(update, "newHandle");

            var content = Json.Obj(m, "serverContent");
            if (content.Count > 0)
            {
                if (Json.Bool(content, "interrupted"))
                {
                    if (Output != null) Output.Drop();
                    Raise(Interrupted);
                }
                string heard = Json.Str(Json.Obj(content, "inputTranscription"), "text");
                if (heard.Length > 0)
                {
                    long now = Clock();
                    lock (words)
                    {
                        if (heardOver) { heardWords.Length = 0; heardOver = false; }
                        heardWords.Append(heard);
                        // Words before anyone has made a sound since the last decision are that decision's late words: they
                        // are dropped, never carried into this window's transcript (R23).
                        if (!awaitingOnset)
                        {
                            if (turnOver) { userWords.Length = 0; turnOver = false; turnSerial++; }
                            // Words while the first stretch after a refusal is still going may be the refused speech's: unsure.
                            if (suspect) tainted = true;
                            userWords.Append(heard);
                        }
                    }
                    Interlocked.Exchange(ref lastHeardAt, now);
                    Interlocked.Exchange(ref lastSpeechAt, now);
                    Interlocked.Exchange(ref audioSpeechSince, -1);
                    Raise(Heard, heard);
                }
                foreach (var part in Json.Arr(Json.Obj(content, "modelTurn"), "parts"))
                {
                    var inline = Json.Obj(part, "inlineData");
                    if (!Json.Str(inline, "mimeType").StartsWith("audio/pcm", StringComparison.OrdinalIgnoreCase)) continue;
                    byte[] sound;
                    try { sound = Convert.FromBase64String(Json.Str(inline, "data")); }
                    catch (FormatException) { continue; }
                    lastBusyAt = Clock();
                    if (Output != null && !stopping) Output.Play(sound);
                }
                string said = Json.Str(Json.Obj(content, "outputTranscription"), "text");
                if (said.Length > 0) Raise(Said, said);
                if (Json.Bool(content, "turnComplete") || Json.Bool(content, "interrupted")) EndTurn();
            }

            var calls = Json.Arr(Json.Obj(m, "toolCall"), "functionCalls");
            if (calls.Length > 0) Called(calls);
            foreach (var id in Json.Arr(Json.Obj(m, "toolCallCancellation"), "ids"))
            {
                var text = id as string;
                if (text != null) lock (gate) cancelled.Add(text);
            }
            return m.ContainsKey("goAway");
        }

        /// <summary>
        /// Gemini's turn is over (turnComplete) or was cut short (interrupted): the person's next words start a new turn's
        /// transcript. Voice ID's window is not touched by this or any other server message (ruling R22).
        /// </summary>
        void EndTurn()
        {
            string said = null;
            lock (words)
            {
                if (!turnOver) turnOver = true;
                if (!heardOver)
                {
                    heardOver = true;
                    said = heardWords.ToString().Trim();
                }
            }
            if (said != null) Raise(TurnEnded, said);
        }

        /// <summary>Whether the window is still settling: speech being heard, or a piece not yet scored. Under the `words` lock.</summary>
        bool Unsettled()
        {
            if (current != null) return true;
            foreach (var p in window) if (p.Verdict == null) return true;
            return false;
        }

        void Called(object[] raw)
        {
            var list = new List<LiveCall>();
            foreach (var item in raw)
            {
                var fc = item as Dictionary<string, object>;
                if (fc == null) continue;
                list.Add(new LiveCall { Id = Json.Str(fc, "id"), Name = Json.Str(fc, "name"), Args = Json.Obj(fc, "args") });
            }
            if (list.Count == 0) return;
            // The words as they stand when the call comes, and which turn they belong to.
            string wordsAtCall;
            int serialAtCall, decisionsAtCall;
            lock (words) { wordsAtCall = userWords.ToString().Trim(); serialAtCall = turnSerial; decisionsAtCall = decisions; }
            var calls = list.ToArray();
            var handler = ToolCalled;
            ThreadPool.QueueUserWorkItem(delegate
            {
                // One call message decides at a time: a second one waits, and gets only what the first did not count.
                lock (calling)
                {
                    WindowVerdict verdict;
                    string transcript;
                    lock (words)
                    {
                        // Wait (at most 1.5 s) for speech still being heard to end and its pieces to be scored, and for the words to settle.
                        long until = Clock() + CallWaitMs;
                        while (!stopping && Clock() < until && (Unsettled() || Clock() - LastHeardAt < WordsQuietMs)) Monitor.Wait(words, 50);
                        if (stopping) return;
                        if (decisions != decisionsAtCall)
                        {
                            // Another decision was made after this call came (for the same request or not): its words and its
                            // window are no longer its own. Unsure, with no words, and nothing is taken from the window (R23).
                            verdict = new WindowVerdict { Stale = true };
                            transcript = "";
                        }
                        else
                        {
                            verdict = Decide();
                            // The person's words of the call's turn: if a new turn began while the call waited, those of the call's own.
                            transcript = turnSerial == serialAtCall ? userWords.ToString().Trim() : wordsAtCall;
                            userWords.Length = 0;
                            heardWords.Length = 0;
                            turnOver = false;
                            turnSerial++;
                        }
                    }
                    if (handler == null)
                    {
                        foreach (var c in calls) Respond(c.Id, c.Name, "failed: that didn't work.");
                        return;
                    }
                    try { handler(calls, transcript, verdict); }
                    catch (Exception) { foreach (var c in calls) Respond(c.Id, c.Name, "failed: that didn't work."); }
                }
            });
        }

        /// <summary>
        /// A gate decision: the window's verdict now, then the window moves on. Only pieces that are scored and whose stretch has
        /// ended leave it; speech still being heard (and its pieces so far) stays for the next decision. The flags start again.
        /// Under the `words` lock.
        /// </summary>
        WindowVerdict Decide()
        {
            var verdict = new WindowVerdict();
            var pieces = new StretchVerdict[window.Count];
            for (int i = 0; i < window.Count; i++) pieces[i] = window[i].Verdict ?? StretchVerdict.Of(VoiceGate.Unsure);
            verdict.Pieces = pieces;
            verdict.Unfinished = Unsettled();
            // Stray audio that was heard, apart from what was only never sent (speech in the warm-up, and the rest of it):
            // the first can have late words still to come, the second cannot.
            bool heardStray = stray;
            verdict.Stray = stray || unsent;
            // The rest of speech whose start fell in the warm-up: whatever its pieces say, its words are cut short.
            foreach (var p in window) if (p.Of.Cut) verdict.Stray = true;
            if (current != null && current.Cut) verdict.Stray = true;
            verdict.Tainted = tainted;
            verdict.Poisoned = poisoned;
            window.RemoveAll(p => p.Verdict != null && p.Of.Finished);
            stray = tainted = poisoned = unsent = false;
            decisions++;
            awaitingOnset = true;
            // A decision that refused someone's speech (not just an empty window) watches for that speech's late words.
            bool owner = verdict.Clean && VoiceGate.Combine(pieces) == VoiceGate.Owner;
            bool heardSomeone = heardStray || verdict.Unfinished;
            foreach (var p in pieces) if (p.Who != VoiceGate.Owner) heardSomeone = true;
            long now = Clock();
            if (!owner && heardSomeone) refusedSpeechAt = now;
            // A decision that heard nothing at all (a second call for the same request) leaves the watch as it was: only a
            // stretch that has ended since can end it.
            bool heardNothing = pieces.Length == 0 && !heardSomeone;
            // A decision made unsure by such late words alone keeps the watch, but only while more of them can still be
            // coming (LateWordsMs after the refusal of the speech itself): the watch cannot keep itself going for ever.
            bool moreLateWords = verdict.Tainted && now - refusedSpeechAt < LateWordsMs;
            suspect = !owner && (heardSomeone || moreLateWords || (suspect && heardNothing));
            return verdict;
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
    }
}

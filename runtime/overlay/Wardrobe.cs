// The wardrobe as the bot reads it: the add-ons Clawd can wear, the clips it can play and the moves it makes by
// itself. The runtime holds the catalogue (shared/wardrobe.mjs, GET /v1/wardrobe) and has checked every piece; this
// only reads it. A piece that cannot be drawn is skipped, never guessed at.
//
// What the bot is wearing comes with every state, art and all (state.look.worn), so a change of clothes never waits
// for the catalogue.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MiniBot
{
    /// <summary>A small piece of pixel art worn on Clawd: in one slot, placed from the part it is worn on (see Clawd.cs).</summary>
    public class Addon
    {
        public string Id, Name, Slot;
        public Dictionary<char, Color> Palette;
        public string[] Art;
        public int AtX, AtY;
        /// <summary>Tells one picture from another, so the bot is redrawn when what it wears changes.</summary>
        public string Key = "";

        public int Width { get { return Art.Length == 0 ? 0 : Art[0].Length; } }
        public int Height { get { return Art.Length; } }

        static readonly string[] Slots = { "head", "eyes", "neck", "feet", "hand" };

        static bool IsWhole(object v)
        {
            if (v is int) return true;
            if (v is long || v is double || v is decimal)
            {
                double d = Convert.ToDouble(v);
                return d == Math.Floor(d) && Math.Abs(d) < 1000;
            }
            return false;
        }

        /// <summary>An add-on as the runtime sends it ({ id, name, slot, palette, art, at }), or null when it cannot be drawn.</summary>
        public static Addon From(Dictionary<string, object> raw)
        {
            try
            {
                var a = new Addon
                {
                    Id = Json.Str(raw, "id"),
                    Name = Json.Str(raw, "name"),
                    Slot = Json.Str(raw, "slot"),
                    Palette = new Dictionary<char, Color>()
                };
                if (a.Id.Length == 0 || Array.IndexOf(Slots, a.Slot) < 0) return null;
                if (a.Name.Length == 0) a.Name = a.Id;
                foreach (var entry in Json.Obj(raw, "palette"))
                {
                    var hex = entry.Value as string;
                    if (entry.Key.Length != 1 || hex == null || hex.Length != 7 || hex[0] != '#') return null;
                    a.Palette[entry.Key[0]] = ColorTranslator.FromHtml(hex);
                }
                var rows = Json.Arr(raw, "art");
                if (rows.Length == 0) return null;
                a.Art = new string[rows.Length];
                for (int y = 0; y < rows.Length; y++)
                {
                    var row = rows[y] as string;
                    if (row == null || row.Length == 0 || row.Length != (rows[0] as string ?? "").Length) return null;
                    a.Art[y] = row.Replace(' ', '.');
                }
                var at = Json.Arr(raw, "at");
                if (at.Length != 2 || !IsWhole(at[0]) || !IsWhole(at[1])) return null;
                a.AtX = Convert.ToInt32(at[0]);
                a.AtY = Convert.ToInt32(at[1]);
                string text = Json.Write(raw);
                a.Key = a.Id + ":" + text.Length + ":" + text.GetHashCode();
                return a;
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>One pose of a clip: Clawd's parts, a lift and a lean in cells, and how long it is held.</summary>
    public class ClipStep
    {
        public string Eyes = "open", Arms = "down", Feet = "both";
        public int Lift, Lean, Ms;
    }

    /// <summary>A short animation played on the spot: poses for Clawd, or pictures in its own grid for a bot with its own sprite.</summary>
    public class Clip
    {
        public string Id;
        public List<ClipStep> Steps;
        public List<KeyValuePair<string[], int>> Pictures;   // each picture's rows, and how long it shows

        public static Clip From(Dictionary<string, object> raw)
        {
            if (raw == null || raw.Count == 0) return null;
            var clip = new Clip { Id = Json.Str(raw, "id"), Steps = new List<ClipStep>(), Pictures = new List<KeyValuePair<string[], int>>() };
            foreach (var s in Json.Arr(raw, "steps").OfType<Dictionary<string, object>>())
                clip.Steps.Add(new ClipStep
                {
                    Eyes = Json.Str(s, "eyes", "open"),
                    Arms = Json.Str(s, "arms", "down"),
                    Feet = Json.Str(s, "feet", "both"),
                    Lift = Json.Int(s, "lift"),
                    Lean = Json.Int(s, "lean"),
                    Ms = Json.Int(s, "ms", 150)
                });
            foreach (var p in Json.Arr(raw, "pictures").OfType<Dictionary<string, object>>())
            {
                var rows = Json.Arr(p, "rows").OfType<string>().ToArray();
                if (rows.Length > 0) clip.Pictures.Add(new KeyValuePair<string[], int>(rows, Json.Int(p, "ms", 200)));
            }
            return clip.Steps.Count > 0 || clip.Pictures.Count > 0 ? clip : null;
        }
    }

    /// <summary>One step of a habit: play, walk, sit, hang, peek, nap, wave, look-at-cursor, say, wait or home.</summary>
    public class Step
    {
        public string Do, Clip, To, Text;
        public int Times = 1, Ms;
    }

    /// <summary>A move: a name, when it plays, whether it is on, a clip of its own if it has one, and its steps.</summary>
    public class MoveDef
    {
        public string Id, Name, Trigger;
        public bool On = true, BuiltIn;
        public Clip Own;
        public List<Step> Steps;

        public static MoveDef From(Dictionary<string, object> raw, bool builtIn)
        {
            if (raw == null) return null;
            var habit = Json.Obj(raw, "habit");
            var move = new MoveDef
            {
                Id = Json.Str(raw, "id"),
                Name = Json.Str(raw, "name"),
                Trigger = Json.Str(habit, "trigger"),
                On = Json.Bool(raw, "on", true),
                BuiltIn = builtIn,
                Own = Clip.From(Json.Obj(raw, "clip")),
                Steps = new List<Step>()
            };
            foreach (var s in Json.Arr(habit, "steps").OfType<Dictionary<string, object>>())
                move.Steps.Add(new Step
                {
                    Do = Json.Str(s, "do"),
                    Clip = Json.Has(s, "clip") ? Json.Str(s, "clip") : null,
                    To = Json.Has(s, "to") ? Json.Str(s, "to") : null,
                    Text = Json.Has(s, "text") ? Json.Str(s, "text") : null,
                    Times = Json.Int(s, "times", 1),
                    Ms = Json.Int(s, "ms", 0)
                });
            if (move.Id.Length == 0 || move.Trigger.Length == 0 || move.Steps.Count == 0) return null;
            if (move.Name.Length == 0) move.Name = move.Id;
            return move;
        }
    }

    public static class Wardrobe
    {
        /// <summary>The built-in add-ons, in slot order (head, eyes, neck, feet, hand).</summary>
        public static List<Addon> Addons = new List<Addon>();
        public static Dictionary<string, Clip> Clips = new Dictionary<string, Clip>();
        /// <summary>The built-in moves: the idle habits, then a reaction for each thing the PC reports.</summary>
        public static List<MoveDef> Habits = new List<MoveDef>();
        /// <summary>Whether the catalogue has been read from the runtime.</summary>
        public static bool Loaded;

        static readonly Dictionary<string, List<Addon>> worn = new Dictionary<string, List<Addon>>();

        /// <summary>Takes in the runtime's GET /v1/wardrobe reply.</summary>
        public static void Load(Dictionary<string, object> reply)
        {
            var addons = new List<Addon>();
            foreach (var raw in Json.Arr(reply, "addons").OfType<Dictionary<string, object>>())
            {
                var a = Addon.From(raw);
                if (a != null) addons.Add(a);
            }
            var clips = new Dictionary<string, Clip>();
            foreach (var raw in Json.Arr(reply, "clips").OfType<Dictionary<string, object>>())
            {
                var c = Clip.From(raw);
                if (c != null && !string.IsNullOrEmpty(c.Id)) clips[c.Id] = c;
            }
            var habits = new List<MoveDef>();
            foreach (var raw in Json.Arr(reply, "habits").OfType<Dictionary<string, object>>())
            {
                var m = MoveDef.From(raw, true);
                if (m != null) habits.Add(m);
            }
            Addons = addons;
            Clips = clips;
            Habits = habits;
            Loaded = true;
        }

        /// <summary>What the state's look says Clawd wears, ready to draw (read once for each look, as Sprite.From does).</summary>
        public static List<Addon> Worn(Dictionary<string, object> look)
        {
            var items = Json.Arr(look, "worn");
            if (items.Length == 0) return new List<Addon>();
            string text;
            try { text = Json.Write(items); }
            catch (Exception) { return new List<Addon>(); }
            List<Addon> known;
            if (worn.TryGetValue(text, out known)) return known;
            var list = new List<Addon>();
            foreach (var raw in items.OfType<Dictionary<string, object>>())
            {
                var a = Addon.From(raw);
                if (a != null && !list.Any(x => x.Slot == a.Slot)) list.Add(a);
            }
            if (worn.Count > 40) worn.Clear();
            worn[text] = list;
            return list;
        }
    }
}

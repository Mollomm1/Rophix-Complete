using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Roblox.TextFilter;

// Chat filter. Hashes what it catches one # per character, like roblox did.
//
// Text is first normalized so the usual tricks all look the same: unicode lookalikes (cyrillic/greek letters,
// fullwidth, 𝐛𝐨𝐥𝐝, ⓒⓘⓡⓒⓛⓔⓓ, ᴀ small caps, upside down, 🇫 flags), accents, zero width and other invisible characters,
// stretched letters (shiiiit), then words are matched with leetspeak (sh1t, a$$, f*ck, phuck). Split words are joined
// back up: "f u c k", "f.u.c.k", "fu ck", "a ss", "dis cord".
//
// Data/blocked-words.txt (edited from the admin chat filter page, reread when it changes):
//   word       whole word, plus plural and -ed/-er/-ing/-y endings
//   *word*     anywhere inside a word
//   word*      words starting with it      *word   words ending with it
//   two words  a phrase, any spacing or punctuation between the words
//   !entry     under 13 only
//   @entry     contact alias (ig, sc, dc...): only blocked after "add/my/dm/on/user..." or when followed by ":"
//   +word      allowed: never filtered (scunthorpe, cocktail, grape...)
//   +two words allowed join: those words side by side aren't a split word ("pen is" isn't "penis")
//   ?entry     score only: counts toward the message's risk score but isn't hashed by itself ("add me", "how old are you")
//   %weight N label        weight (and label) of the entries below it, default 2
//   %threshold N           13+: a message scoring N or more is hashed whole (default 8)
//   %threshold-kid N       same for under 13 (default 5)
//
// Risk score: every hit adds its weight (overlapping hits count once, at the highest weight), split words add 1, and
// unicode/invisible tricks add 2 when anything was caught. Over the threshold the whole message goes, so "add me on
// discord its xyz_123" loses the handle too, not just "discord".
//
// Contact info is blocked for everyone, in code: links (also "x dot com", "x(.)gg"), discord invites and tags,
// t.me links, emails (also "x (at) y dot com"), @handles and phone numbers (also spelled out, "five five five...").
// Under 13 additionally loses any 5+ digit number.
public class WordFilter
{
	private static readonly TimeSpan Budget = TimeSpan.FromMilliseconds(250);
	private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.Compiled;

	private readonly string _path;
	private readonly object _gate = new();
	private DateTime? _stamp;
	private Rules _adult = new(), _kid = new();

	public WordFilter(IHostEnvironment env) : this(Path.Combine(env.ContentRootPath, "Data", "blocked-words.txt")) { }

	internal WordFilter(string path)
	{
		_path = path;
	}

	public string Over13(string text) => Run(text, false).Text;

	public string Under13(string text) => Run(text, true).Text;

	/// <summary>What the filter did and why: filtered text, risk score, the threshold it was held to and the reasons.</summary>
	public Result Explain(string text, bool under13) => Run(text, under13);

	public sealed record Result(string Text, int Score, int Threshold, bool Whole, IReadOnlyList<string> Reasons);

	// ---------------------------------------------------------------- word list

	// entries sharing a weight, label and score-only flag
	private sealed class Bucket
	{
		public int W;
		public string Label = "word";
		public bool ScoreOnly;
		public bool App; // a contact app ("off platform", "contact app" sections): the handle typed after it goes too
		public readonly List<string> Whole = new(), Sub = new(), Start = new(), End = new(), Alias = new(), Phrase = new();
		public Regex? WholeRx, SubRx, StartRx, EndRx, ExactRx, AliasRx, PhraseRx;
		public IEnumerable<Regex?> All => new[] { WholeRx, SubRx, StartRx, EndRx, ExactRx, AliasRx, PhraseRx };
	}

	private sealed class Rules
	{
		public List<Bucket> Buckets = new();
		public int Threshold = 8;
		public string[] Allowed = Array.Empty<string>();
		public HashSet<string> AllowedJoins = new(); // "+pen is": these words next to each other aren't a split word
	}

	private (Rules adult, Rules kid) Load()
	{
		lock (_gate)
		{
			var stamp = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : DateTime.MinValue;
			if (stamp == _stamp) return (_adult, _kid);
			_stamp = stamp;
			var lines = File.Exists(_path) ? File.ReadAllLines(_path) : Array.Empty<string>();
			_adult = Build(lines, false);
			_kid = Build(lines, true);
			// compiled regexes jit on their first match, which can blow the match timeout and hash a whole message.
			// Pay that here, once per (re)load, instead of on someone's chat line
			Warm(_adult); Warm(_kid);
			return (_adult, _kid);
		}
	}

	private static Rules Build(IEnumerable<string> lines, bool kid)
	{
		var rules = new Rules { Threshold = kid ? 5 : 8 };
		var buckets = new Dictionary<(int, string, bool), Bucket>();
		var allowed = new List<string>();
		int weight = 2; var label = "word";
		foreach (var raw in lines)
		{
			var l = raw.Trim().ToLowerInvariant();
			if (l.Length == 0 || l.StartsWith('#')) continue;
			if (l[0] == '%')
			{
				var parts = l[1..].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
				if (parts.Length >= 2 && int.TryParse(parts[1], out var v))
				{
					if (parts[0] == "weight") { weight = Math.Clamp(v, 0, 100); label = parts.Length > 2 ? parts[2].Trim() : "word"; }
					else if (parts[0] == "threshold" && !kid) rules.Threshold = Math.Max(1, v);
					else if (parts[0] == "threshold-kid" && kid) rules.Threshold = Math.Max(1, v);
				}
				continue;
			}
			if (l[0] == '+')
			{
				var a = Regex.Replace(l[1..].Trim(), @"\s+", " ");
				if (a.Contains(' ')) rules.AllowedJoins.Add(a); else if (a.Length > 0) allowed.Add(a);
				continue;
			}
			var kidsOnly = false; var isAlias = false; var scoreOnly = false;
			while (l.Length > 0 && l[0] is '!' or '@' or '?')
			{
				if (l[0] == '!') kidsOnly = true; else if (l[0] == '@') isAlias = true; else scoreOnly = true;
				l = l[1..];
			}
			if (kidsOnly && !kid) continue;
			var core = l.Trim('*').Trim();
			if (core.Length == 0) continue;
			if (!buckets.TryGetValue((weight, label, scoreOnly), out var b))
				buckets[(weight, label, scoreOnly)] = b = new Bucket
				{
					W = weight, Label = label, ScoreOnly = scoreOnly, App = !scoreOnly && (label.Contains("platform") || label.Contains("contact"))
				};
			var pat = Pattern(core);
			if (core.Contains(' ')) b.Phrase.Add(pat);
			else if (isAlias) b.Alias.Add(pat);
			else if (l.StartsWith('*') && l.EndsWith('*')) b.Sub.Add(pat);
			else if (l.EndsWith('*')) b.Start.Add(pat);
			else if (l.StartsWith('*')) b.End.Add(pat);
			else b.Whole.Add(pat);
		}
		static Regex? Rx(string pre, List<string> parts, string post) =>
			parts.Count == 0 ? null : new Regex(pre + "(?:" + string.Join("|", parts.Distinct()) + ")" + post, Opts, Budget);
		// endings: s, es, ed, er, ers, in, ing, y, ies, ied, and trailing junk (digits, punctuation, symbols)
		const string suffix = "(?:e?[rd]?[s5$z]*|in[g9]?[s5z]?|y|ie[sd])";
		const string junk = "[^a-z]*";
		foreach (var b in buckets.Values)
		{
			b.WholeRx = Rx("^" + junk + "?", b.Whole, suffix + junk + "$");
			b.SubRx = Rx("", b.Sub, "");
			b.StartRx = Rx("^" + junk + "?", b.Start, "");
			b.EndRx = Rx("", b.End, junk + "$");
			b.ExactRx = Rx("^" + junk + "?", b.Whole.Concat(b.Sub).Concat(b.Start).Concat(b.End).ToList(), suffix + junk + "$");
			b.AliasRx = Rx("^" + junk + "?", b.Alias, junk + "$");
			b.PhraseRx = Rx("(?<![a-z0-9])", b.Phrase, "(?![a-z])");
		}
		// heavier first, so overlapping hits report their worst reason
		rules.Buckets = buckets.Values.OrderByDescending(b => b.W).ToList();
		rules.Allowed = allowed.Distinct().OrderByDescending(a => a.Length).ToArray();
		return rules;
	}

	private static readonly string[] WarmText = { "warm up a$$ f u c k dis cord my ig: x 555-123-4567 me@x.com x dot com", "" };

	private static void Warm(Rules r)
	{
		foreach (var rx in r.Buckets.SelectMany(b => b.All).Concat(new[] { Url, Domain, DomainSpelled, DomainSpaced, Invite, Email, Handle, Tag, Ours }))
			foreach (var t in WarmText)
				try { rx?.Match(t); } catch (RegexMatchTimeoutException) { }
	}

	/// <summary>Loads the list and runs every regex once, so the first real message isn't slow.</summary>
	public void WarmUp()
	{
		Load();
		Over13(WarmText[0]); Under13(WarmText[0]);
	}

	// one letter of a blocked word: its leetspeak lookalikes, repeated any number of times
	private static string Pattern(string word)
	{
		var sb = new StringBuilder();
		foreach (var c in word)
		{
			if (c == ' ') { sb.Append("[^a-z0-9]*"); continue; }
			sb.Append(c switch
			{
				'a' => "[a@4*#]", 'b' => "[b8]", 'c' => "[c(]", 'e' => "[e3*#]", 'f' => "(?:f|ph)", 'g' => "[g96]",
				'i' => "[i1!l|*#]", 'k' => "[kq]", 'l' => "[l1|i!]", 'o' => "[o0*#]", 's' => "[s5$z]", 't' => "[t7+]",
				'u' => "[uv*#]", 'z' => "[z2s]",
				_ => Regex.Escape(c.ToString())
			});
			sb.Append('+');
		}
		return sb.ToString();
	}

	// ---------------------------------------------------------------- normalization

	// normalized text, and for every normalized char the original range it came from
	private sealed class Norm
	{
		public string Text = "";
		public int Tricks; // invisible characters, lookalike letters, fullwidth/math/circled/flag letters
		public int[] From = Array.Empty<int>(), To = Array.Empty<int>();
	}

	private static readonly Dictionary<char, string> Glyphs = BuildGlyphs();

	private static Dictionary<char, string> BuildGlyphs()
	{
		var d = new Dictionary<char, string>();
		void Map(string from, string to) { foreach (var c in from) d[c] = to; }
		// cyrillic
		Map("аɑα", "a"); Map("бвъьβƃ", "b"); Map("сςϲ¢©ɔ", "c"); Map("ԁδđðɗ∂", "d"); Map("еёэεǝ€∑ɛ", "e"); Map("ƒɟғ", "f");
		Map("ɡɢ", "g"); Map("нһħɥ", "h"); Map("іїιı¡ɪ", "i"); Map("јʝ", "j"); Map("кκĸӄқ", "k"); Map("ӏłŀ£ʟ", "l");
		Map("мɯ", "m"); Map("пηπɴ", "n"); Map("оοσøθ", "o"); Map("рρþ", "p"); Map("ԛ", "q"); Map("гяɾɹ®ʀ", "r");
		Map("ѕſ", "s"); Map("тτʇ", "t"); Map("цμυ", "u"); Map("ѵνʌ", "v"); Map("шщԝωʍ", "w"); Map("хχ×", "x");
		Map("уүγ¥ʎʏ", "y"); Map("ζ", "z");
		// small caps that unicode normalization leaves alone
		Map("ᴀ", "a"); Map("ʙ", "b"); Map("ᴄ", "c"); Map("ᴅ", "d"); Map("ᴇ", "e"); Map("ꜰ", "f"); Map("ʜ", "h"); Map("ᴊ", "j");
		Map("ᴋ", "k"); Map("ᴍ", "m"); Map("ᴏ", "o"); Map("ᴘ", "p"); Map("ǫ", "q"); Map("ꜱ", "s"); Map("ᴛ", "t"); Map("ᴜ", "u");
		Map("ᴠ", "v"); Map("ᴡ", "w"); Map("ᴢ", "z"); Map("ɐ", "a");
		Map("ß", "ss"); Map("æ", "ae"); Map("œ", "oe");
		// apostrophe lookalikes all become ', which stays inside a word ("it's" is one word, not "it" + "s")
		Map("’‘`´ʼ′", "'");
		return d;
	}

	private static bool Invisible(int cp) =>
		cp is 0xAD or 0x34F or 0x61C or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x180E or 0x3164 or 0xFEFF or 0xFFA0
		|| (cp >= 0x200B && cp <= 0x200F) || (cp >= 0x202A && cp <= 0x202E) || (cp >= 0x2060 && cp <= 0x206F)
		|| (cp >= 0xFE00 && cp <= 0xFE0F) || (cp >= 0xE0000 && cp <= 0xE01EF) || (cp >= 0x1D173 && cp <= 0x1D17A);

	private static Norm Normalize(string text)
	{
		var sb = new StringBuilder(text.Length);
		var from = new List<int>(text.Length); var to = new List<int>(text.Length);
		int start = 0, end = 0, tricks = 0;
		void Emit(char c)
		{
			var n = sb.Length;
			// runs longer than 3 collapse ("shiiiiiit" -> "shiiit"), which also keeps the regexes cheap. Not digits:
			// "1000000" has to keep its length for the phone/number checks
			if (n >= 3 && !char.IsAsciiDigit(c) && sb[n - 1] == c && sb[n - 2] == c && sb[n - 3] == c) { to[n - 1] = end; return; }
			sb.Append(c); from.Add(start); to.Add(end);
		}
		for (var i = 0; i < text.Length; i++)
		{
			start = i;
			int cp = text[i];
			if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { cp = char.ConvertToUtf32(text[i], text[i + 1]); i++; }
			end = i + 1;
			if (Invisible(cp)) { tricks++; continue; }
			if (cp >= 0x1F1E6 && cp <= 0x1F1FF) { tricks++; Emit((char)('a' + cp - 0x1F1E6)); continue; } // 🇦..🇿
			if ((cp >= 0xD800 && cp <= 0xDFFF) || cp == 0x2800) { Emit(' '); continue; }
			string d;
			try { d = char.ConvertFromUtf32(cp).Normalize(NormalizationForm.FormKD); }
			catch (ArgumentException) { d = " "; }
			// fullwidth, 𝐦𝐚𝐭𝐡, ⓒⓘⓡⓒⓛⓔⓓ: outside latin, but decompose to plain letters (accents on latin letters don't count)
			if (cp > 0x24F && d.Any(x => x is >= 'A' and <= 'Z' or >= 'a' and <= 'z')) tricks++;
			foreach (var raw in d)
			{
				var cat = char.GetUnicodeCategory(raw);
				if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format) continue;
				var c = char.ToLowerInvariant(raw);
				if (char.IsWhiteSpace(c) || cat == UnicodeCategory.Control) c = c == '\n' ? '\n' : ' ';
				else if (c > '9' && char.IsDigit(c)) { var v = (int)char.GetNumericValue(c); if (v >= 0 && v <= 9) c = (char)('0' + v); }
				if (Glyphs.TryGetValue(c, out var m)) { if (m != "'" && c > 0xFF) tricks++; foreach (var x in m) Emit(x); }
				else Emit(c);
			}
		}
		return new Norm { Text = sb.ToString(), From = from.ToArray(), To = to.ToArray(), Tricks = tricks };
	}

	// ---------------------------------------------------------------- matching

	private readonly record struct Tok(int Start, int End);

	private static bool TokenChar(char c) => char.IsLetterOrDigit(c) || "@$!|*#+'".IndexOf(c) >= 0;

	private static List<Tok> Tokens(string n)
	{
		var list = new List<Tok>();
		for (var i = 0; i < n.Length;)
		{
			if (!TokenChar(n[i])) { i++; continue; }
			var s = i;
			while (i < n.Length && TokenChar(n[i])) i++;
			list.Add(new Tok(s, i));
		}
		return list;
	}

	// a string built from tokens, and where each of its chars sits in the normalized text
	private readonly record struct Piece(string Text, int[] Map);

	private static Piece Join(string n, List<Tok> toks, int a, int b)
	{
		var sb = new StringBuilder(); var map = new List<int>();
		for (var k = a; k <= b; k++)
			for (var i = toks[k].Start; i < toks[k].End; i++) { sb.Append(n[i]); map.Add(i); }
		return new Piece(sb.ToString(), map.ToArray());
	}

	// an allowed word covering the hit ("cocktail" around "cock") cancels it
	private static bool Allowed(Rules r, string t, int s, int e)
	{
		foreach (var a in r.Allowed)
			for (var i = t.IndexOf(a, StringComparison.Ordinal); i >= 0; i = t.IndexOf(a, i + 1, StringComparison.Ordinal))
				if (i <= s && i + a.Length >= e) return true;
		return false;
	}

	// something caught, in normalized text coordinates. Mask false = only counts toward the score
	private readonly record struct Hit(int S, int E, int W, string Why, bool Mask = true, bool App = false);

	private static void Add(Rules r, Bucket b, Piece p, Match m, bool split, List<Hit> hits)
	{
		if (!m.Success || m.Length == 0) return;
		if (Allowed(r, p.Text, m.Index, m.Index + m.Length)) return;
		// one word: hash all of it ("discordd", "motherfucker"), not just the part that matched
		var (s, e) = split ? (m.Index, m.Index + m.Length) : (0, p.Text.Length);
		hits.Add(new Hit(p.Map[s], p.Map[e - 1] + 1, b.W + (split ? 1 : 0), split ? b.Label + " (split)" : b.Label, !b.ScoreOnly, b.App));
	}

	// split: p is several words joined back up
	private static void Scan(Rules r, Piece p, bool anchoredOnly, bool split, List<Hit> hits)
	{
		foreach (var b in r.Buckets)
		{
			if (anchoredOnly)
			{
				if (b.ExactRx != null) Add(r, b, p, b.ExactRx.Match(p.Text), split, hits);
				continue;
			}
			if (b.WholeRx != null) Add(r, b, p, b.WholeRx.Match(p.Text), split, hits);
			if (b.StartRx != null) Add(r, b, p, b.StartRx.Match(p.Text), split, hits);
			if (b.EndRx != null) Add(r, b, p, b.EndRx.Match(p.Text), split, hits);
			if (b.SubRx != null) foreach (Match m in b.SubRx.Matches(p.Text)) Add(r, b, p, m, split, hits);
		}
	}

	// words that make "ig", "sc", "dc"... mean a contact
	private static readonly HashSet<string> Cues = new()
	{
		"add", "adding", "addme", "my", "me", "ur", "your", "yours", "on", "dm", "dms", "pm", "hmu", "msg", "message", "text", "txt",
		"user", "username", "usr", "name", "acc", "account", "handle", "call", "join", "server", "srv", "link", "invite", "inv",
		"friend", "frend", "follow", "contact", "chat", "talk", "via", "thru", "through", "is", "its", "it's", "at",
		// short text and slang: "whats ur disco", "u got sc", "drop ur ig", "gimme ur snap"
		"u", "ya", "yu", "urs", "yr", "yur", "whats", "wats", "wuts", "whts", "what's", "wat's", "wat", "wut", "wht", "what",
		"drop", "send", "snd", "gimme", "give", "giv", "got", "get", "have", "hav", "hv", "use", "lmk", "inbox", "mine", "addd"
	};

	// words after an alias that aren't the handle itself: "add me on sc pls"
	private static readonly HashSet<string> NotHandles = new()
	{
		"pls", "plz", "please", "lol", "lmao", "bro", "ok", "okay", "too", "and", "or", "if", "then", "me", "now", "rn", "thx", "ty",
		"so", "to", "we", "i", "u", "you", "later", "tmr", "tomorrow", "maybe", "instead", "fr", "asap", "real", "quick",
		"tonight", "today", "down", "dead", "broken", "lagging", "bad", "good", "cool", "fun", "dumb", "better", "worse", "the", "a",
		"server", "app", "not", "kinda", "sometimes", "always", "never", "for", "with", "in", "about", "free"
	};

	// short text spelled out, so phrases are written once in plain english and still catch "how old r u",
	// "wats ur numba", "dnt tell ur parents", "snd pix". Only phrases are matched against this
	private static readonly Dictionary<string, string> Slang = new()
	{
		["u"] = "you", ["ya"] = "you", ["yu"] = "you", ["yuo"] = "you", ["yoo"] = "you", ["chu"] = "you",
		["r"] = "are", ["ar"] = "are", ["ur"] = "your", ["yr"] = "your", ["yur"] = "your", ["ure"] = "your", ["urs"] = "yours",
		["ru"] = "are you", ["ry"] = "are you", ["wru"] = "where are you", ["wya"] = "where are you at", ["hbu"] = "how about you",
		["wat"] = "what", ["wut"] = "what", ["wht"] = "what", ["wot"] = "what", ["whats"] = "what is", ["wats"] = "what is",
		["wuts"] = "what is", ["whts"] = "what is", ["what's"] = "what is", ["wat's"] = "what is", ["wuts"] = "what is", ["wsp"] = "what is up",
		["hw"] = "how", ["hru"] = "how are you", ["wer"] = "where", ["whr"] = "where", ["were"] = "where", ["wear"] = "where",
		["dont"] = "do not", ["don't"] = "do not", ["dnt"] = "do not", ["dont't"] = "do not", ["doesnt"] = "does not",
		["cant"] = "can not", ["can't"] = "can not", ["wont"] = "will not", ["won't"] = "will not",
		["im"] = "i am", ["i'm"] = "i am", ["ima"] = "i am going to", ["imma"] = "i am going to",
		["gimme"] = "give me", ["giv"] = "give", ["gib"] = "give", ["lemme"] = "let me", ["wanna"] = "want to", ["gonna"] = "going to",
		["tryna"] = "trying to", ["gotta"] = "got to", ["hmu"] = "hit me up", ["lmk"] = "let me know", ["pls"] = "please",
		["plz"] = "please", ["plss"] = "please", ["msg"] = "message", ["txt"] = "text", ["snd"] = "send", ["shw"] = "show",
		["ad"] = "add", ["addme"] = "add me", ["dmme"] = "dm me", ["pms"] = "dm", ["pm"] = "dm", ["dms"] = "dm", ["inbox"] = "dm",
		["pic"] = "pic", ["pics"] = "pic", ["pix"] = "pic", ["pik"] = "pic", ["piks"] = "pic", ["picture"] = "pic", ["pictures"] = "pic",
		["photo"] = "pic", ["photos"] = "pic", ["foto"] = "pic", ["selfie"] = "pic", ["selfies"] = "pic", ["img"] = "pic", ["vid"] = "pic",
		["num"] = "number", ["numba"] = "number", ["numbr"] = "number", ["nmbr"] = "number", ["#"] = "number", ["digits"] = "number",
		["addy"] = "address", ["adress"] = "address", ["addres"] = "address", ["skool"] = "school", ["skl"] = "school",
		["pass"] = "password", ["pw"] = "password", ["pword"] = "password", ["passwrd"] = "password", ["passwd"] = "password",
		["parent"] = "parents", ["mom"] = "parents", ["mum"] = "parents", ["dad"] = "parents", ["mommy"] = "parents", ["daddy"] = "parents",
		["anyone"] = "anyone", ["any1"] = "anyone", ["ne1"] = "anyone", ["no1"] = "no one", ["sum1"] = "someone",
		["bc"] = "because", ["cuz"] = "because", ["coz"] = "because", ["abt"] = "about", ["rn"] = "right now", ["n"] = "and",
		["luv"] = "love", ["ily"] = "i love you", ["bby"] = "baby", ["bae"] = "baby", ["gf"] = "girlfriend", ["bf"] = "boyfriend",
		["irl"] = "in real life", ["rl"] = "real life", ["cam"] = "camera", ["vc"] = "voice chat", ["ft"] = "facetime",
		["alon"] = "alone", ["aloen"] = "alone", ["olny"] = "only", ["sercet"] = "secret", ["secrit"] = "secret", ["sekret"] = "secret"
	};

	private static Piece Expand(string n, List<Tok> toks)
	{
		var sb = new StringBuilder(n.Length + 16); var map = new List<int>(n.Length + 16);
		var at = 0;
		foreach (var t in toks)
		{
			for (; at < t.Start; at++) { sb.Append(n[at]); map.Add(at); }
			var word = n[t.Start..t.End];
			if (Slang.TryGetValue(word.TrimEnd('!', '?', '*'), out var full))
				foreach (var c in full) { sb.Append(c); map.Add(c == full[^1] ? t.End - 1 : t.Start); }
			else
				for (; at < t.End; at++) { sb.Append(n[at]); map.Add(at); }
			at = t.End;
		}
		for (; at < n.Length; at++) { sb.Append(n[at]); map.Add(at); }
		return new Piece(sb.ToString(), map.ToArray());
	}

	private static bool Gap(string n, int from, int to, int max) => to - from <= max && n.IndexOf('\n', from, to - from) < 0;

	// whole: allowed to hide the whole message when the score says so (off when checking pieces across messages)
	private Result Run(string text, bool kid, bool whole = true)
	{
		var (adult, kidRules) = Load();
		var r = kid ? kidRules : adult;
		if (string.IsNullOrEmpty(text)) return new Result(text ?? "", 0, r.Threshold, false, Array.Empty<string>());
		try
		{
			var norm = Normalize(text);
			var n = norm.Text;
			var toks = Tokens(n);
			var hits = new List<Hit>();

			// contact cue: ":" right after token i, or "add/my/on/dm/user..." up to 2 words before it
			bool Cue(int i)
			{
				var after = i + 1 < toks.Count ? n[toks[i].End..toks[i + 1].Start] : n[toks[i].End..];
				if (after.Contains(':') || after.Contains('=') || after.Contains("->")) return true;
				// only words before it count: "ig my mom said" is "i guess", "my ig is" is not
				for (var k = Math.Max(0, i - 2); k < i; k++)
					if (Cues.Contains(n[toks[k].Start..toks[k].End].Trim('\'', '!', '*'))) return true;
				return false;
			}
			// the handle typed after a contact app: "snap: kid123", "my ig is cool_guy", "discord xx_name_xx".
			// strong: there was a cue, take the next word. Otherwise only something that looks like a handle (digits, _ or .)
			void HandleAfter(int i, bool strong)
			{
				var h = i + 1;
				if (h < toks.Count && Gap(n, toks[i].End, toks[h].Start, 4) && n[toks[h].Start..toks[h].End] is "is" or "its" or "it's" or "was")
					h++;
				if (h >= toks.Count || !Gap(n, toks[h - 1].End, toks[h].Start, 4)) return;
				// a plain word is only the handle when it's being given: "ig: bob", "my ig is bob", "snap = bob".
				// "i was on fb ages ago" keeps "ages"
				var given = h != i + 1 || n[toks[i].End..toks[h].Start].IndexOfAny(new[] { ':', '=', '>' }) >= 0;
				strong &= given;
				// handles carry _ and . inside, take the whole run
				var e = toks[h].End;
				while (e < n.Length && (TokenChar(n[e]) || n[e] is '_' or '.' or '-') && !(n[e] == '.' && (e + 1 >= n.Length || !TokenChar(n[e + 1])))) e++;
				var handle = n[toks[h].Start..e].TrimEnd('-', '.');
				var looksLike = handle.Any(c => char.IsAsciiDigit(c) || c is '_' or '.');
				if (!looksLike && (!strong || NotHandles.Contains(handle))) return;
				hits.Add(new Hit(toks[h].Start, e, 3, "contact handle"));
			}

			for (var i = 0; i < toks.Count; i++)
			{
				var p = Join(n, toks, i, i);
				var before = hits.Count;
				Scan(r, p, false, false, hits);
				// a full app name ("discord", "snapchat"): hide the handle after it too
				if (hits.Skip(before).Any(h => h.App)) HandleAfter(i, Cue(i));
				// contact alias: "add me on sc", "my ig is ...", "dc: ..." only count with a cue
				var ab = r.Buckets.FirstOrDefault(b => b.AliasRx != null && b.AliasRx.IsMatch(p.Text));
				if (ab != null && Cue(i) && !Allowed(r, p.Text, 0, p.Text.Length))
				{
					hits.Add(new Hit(toks[i].Start, toks[i].End, ab.W, ab.Label, !ab.ScoreOnly, true));
					HandleAfter(i, true);
				}
			}

			// split words joined back up: any 2-3 neighbours ("fu ck", "dis cord", "a ss") must spell the whole word;
			// longer runs of 1-2 letter bits ("f u c k", "i h a t e u b i t c h") are searched inside as well
			for (var i = 0; i < toks.Count; i++)
			{
				var shortRun = toks[i].End - toks[i].Start <= 2;
				var j = i;
				for (; j + 1 < toks.Count && j - i < 24; j++)
				{
					if (!Gap(n, toks[j].End, toks[j + 1].Start, 5)) break;
					var nextShort = toks[j + 1].End - toks[j + 1].Start <= 2;
					shortRun &= nextShort;
					if (j + 1 - i >= 3 && !shortRun) break;
					var p = Join(n, toks, i, j + 1);
					if (p.Text.Length > 40) break;
					if (j + 1 - i <= 2 && r.AllowedJoins.Count > 0
						&& r.AllowedJoins.Contains(string.Join(" ", Enumerable.Range(i, j + 2 - i).Select(k => n[toks[k].Start..toks[k].End])))) continue;
					Scan(r, p, true, true, hits);
				}
				if (shortRun && j - i >= 2 && (i == 0 || toks[i - 1].End - toks[i - 1].Start > 2 || !Gap(n, toks[i - 1].End, toks[i].Start, 5)))
					Scan(r, Join(n, toks, i, j), false, true, hits);
			}

			// phrases, as typed and with slang spelled out ("how old r u" -> "how old are you")
			var slang = Expand(n, toks);
			foreach (var b in r.Buckets)
				if (b.PhraseRx != null)
				{
					foreach (Match m in b.PhraseRx.Matches(n)) hits.Add(new Hit(m.Index, m.Index + m.Length, b.W, b.Label, !b.ScoreOnly));
					if (slang.Text != n)
						foreach (Match m in b.PhraseRx.Matches(slang.Text))
							if (m.Length > 0) hits.Add(new Hit(slang.Map[m.Index], slang.Map[m.Index + m.Length - 1] + 1, b.W, b.Label, !b.ScoreOnly));
				}

			Contact(n, toks, kid, hits);
			return Score(text, norm, hits, r.Threshold, whole);
		}
		catch (RegexMatchTimeoutException)
		{
			// something pathological: hide it all rather than let it through
			return new Result(Hashed(text), r.Threshold, r.Threshold, true, new[] { "too slow to filter" });
		}
	}

	// ---------------------------------------------------------------- chat history

	// Per user, the last few chat lines. Catches what one message alone can't:
	//  - pieces split over messages: "555" / "123" / "4567", "dis" / "cord", "my snap is" / "kid_123"
	//  - a run of risky messages: each one under the threshold, together well over it
	// Earlier lines can't be taken back, so the line that completes the thing is hidden whole.
	// In memory and per instance: a restart or a second textfilter instance starts fresh, which is fine for 90 seconds of chat.
	private sealed class Line
	{
		public DateTime At;
		public string Text = "";
		public int KidScore, AdultScore;
		public Result Kid = null!, Adult = null!;
	}

	private static readonly TimeSpan Recent = TimeSpan.FromSeconds(90);   // rolling score window
	private static readonly TimeSpan Pieces = TimeSpan.FromSeconds(30);   // split pieces window
	private const int PieceLength = 32;   // only the tail of earlier lines is joined with the new one
	private const int Keep = 8;
	private readonly ConcurrentDictionary<long, List<Line>> _chat = new();
	private int _calls;

	/// <summary>A chat line from a player: filters it with their last few lines in mind.</summary>
	public (Result Kid, Result Adult) Chat(string text, long userId)
	{
		if (userId <= 0 || string.IsNullOrWhiteSpace(text)) return (Run(text, true), Run(text, false));
		var now = DateTime.UtcNow;
		var lines = _chat.GetOrAdd(userId, _ => new List<Line>());
		List<Line> before;
		lock (lines)
		{
			lines.RemoveAll(l => now - l.At > Recent);
			// the same line asked for twice (bubble chat and the chat window) is one message
			var last = lines.LastOrDefault();
			if (last != null && last.Text == text && now - last.At < TimeSpan.FromSeconds(3)) return (last.Kid, last.Adult);
			before = lines.ToList();
		}
		var kid = Run(text, true); var adult = Run(text, false);
		var line = new Line { At = now, Text = text, KidScore = kid.Score, AdultScore = adult.Score };
		line.Kid = WithHistory(kid, text, before, now, true);
		line.Adult = WithHistory(adult, text, before, now, false);
		lock (lines)
		{
			lines.Add(line);
			while (lines.Count > Keep) lines.RemoveAt(0);
		}
		if (Interlocked.Increment(ref _calls) % 2000 == 0)
			foreach (var (id, l) in _chat)
				lock (l) if (l.Count == 0 || now - l[^1].At > Recent) _chat.TryRemove(id, out _);
		return (line.Kid, line.Adult);
	}

	private Result WithHistory(Result cur, string text, List<Line> before, DateTime now, bool kid)
	{
		if (cur.Whole || before.Count == 0) return cur;

		// pieces: the tails of the last few lines + this one, filtered as one message
		var tails = before.Where(l => now - l.At <= Pieces).TakeLast(3).Select(l => l.Text.Length > PieceLength ? l.Text[^PieceLength..] : l.Text).ToList();
		if (tails.Count > 0)
		{
			var joined = string.Join(" ", tails) + " ";
			var all = Run(joined + text, kid, false).Text;
			var mine = all[joined.Length..];
			// something hashed in this line that it didn't hash on its own: it only made sense with the lines before
			for (var k = 0; k < text.Length && k < mine.Length; k++)
				if (mine[k] == '#' && cur.Text[k] != '#' && text[k] != '#')
					return new Result(Hashed(text), cur.Score, cur.Threshold, true, cur.Reasons.Append("split across messages").ToList());
		}

		// rolling score over the last 90 seconds, held to the same threshold: "how old are you" then "where do you live"
		// goes for 13+ too (13 to 17 year olds get the 13+ text)
		var rolling = cur.Score + before.Sum(l => kid ? l.KidScore : l.AdultScore);
		var limit = cur.Threshold;
		if (cur.Score > 0 && rolling >= limit)
			return new Result(Hashed(text), rolling, limit, true, cur.Reasons.Append($"risky messages in a row: {rolling} of {limit}").ToList());
		return cur;
	}

	// ---------------------------------------------------------------- contact info

	// any of these after a literal dot
	private const string Tlds = "com|net|org|gg|io|xyz|lol|tv|ly|app|dev|link|site|online|store|shop|live|club|cc|gd|gl|bio|ru|uk|co|de|fr|nl|pl|es|jp|kr|cn|br|au|ca|ws|gq|ml|tk|cf|ga|pw|su|vip|pro|info|biz|page|click|space|world|zip|mov|fyi|xxx|wtf|gay|sex|cam|chat|social|games|fun|top|icu|cyou|buzz|rest|bar|lat|ink|pics|tech|cloud|host|website|digital|email|ee|lt|lv|cz|sk|hu|ro|ua|by|kz|tr|ir|ph|vn|th|sg|hk|tw|mx|ar|cl|pe|ve|za|ng|eu|ai|sh|ac|nu|cx|tc|vg|fm|ch|se|dk|fi|gr|pt|nz|il|sa|ae|pk|bd|lk|np";
	// these also count with a spelled or bracketed dot ("x dot com", "x(.)gg", "x [dot] net")
	private const string Spelled = "com|net|org|gg|io|xyz|lol|tv|ly|app|dev|link|me|co|ru|uk|site|online|store|shop|live|club|cc|gd|gl|bio|vip|pro|info|biz";
	// and these with a spaced dot ("x . com"), where a sentence ending would otherwise trip it
	private const string Spaced = "com|net|org|xyz|io|ly|app|dev";

	private static readonly Regex Url = new(@"h[\s._-]{0,2}t[\s._-]{0,2}t[\s._-]{0,2}p[\s._-]{0,2}s?[\s._-]{0,3}:[\s._-]{0,3}/[\s._-]{0,2}/\S*|(?<![a-z0-9])w[\s._-]{0,2}w[\s._-]{0,2}w\s*\.\s*\S+", Opts, Budget);
	private static readonly Regex Domain = new(@"(?<![a-z0-9@._-])((?:[a-z0-9][a-z0-9_-]*\.)+)(?:" + Tlds + @")(?![a-z0-9])(?:[/?#:][^\s]*)?", Opts, Budget);
	private static readonly Regex DomainSpelled = new(@"(?<![a-z0-9])[a-z0-9][a-z0-9_-]*(?:\s*[(\[{<]\s*(?:dot|\.|d0t)\s*[)\]}>]\s*|\s+d[o0]t\s+|d[o0]t(?=(?:" + Spelled + @")(?![a-z0-9])))(?:" + Spelled + @")(?![a-z0-9])(?:\s*/\s*\S+)?", Opts, Budget);
	private static readonly Regex DomainSpaced = new(@"(?<![a-z0-9])[a-z0-9][a-z0-9_-]*(?:\s+\.\s*|\s*\.\s+)(?:" + Spaced + @")(?![a-z0-9])(?:\s*/\s*\S+)?", Opts, Budget);
	private static readonly Regex Invite = new(@"(?<![a-z0-9])(?:gg|invite|inv|t\s*\.\s*me|wa\s*\.\s*me)\s*/\s*[a-z0-9_+-]{2,}", Opts, Budget);
	private static readonly Regex Email = new(@"[a-z0-9._%+-]+\s*(?:@|[(\[{<]\s*at\s*[)\]}>])\s*[a-z0-9-]+(?:\s*(?:\.|[(\[{<]\s*(?:dot|\.)\s*[)\]}>]|\s+dot\s+)\s*[a-z]{2,})+", Opts, Budget);
	private static readonly Regex Handle = new(@"(?<![a-z0-9._%+'-])@\s?[a-z0-9_.]{3,}", Opts, Budget);
	private static readonly Regex Tag = new(@"[a-z0-9_.]{2,}\s*#\s*[0-9]{4}(?![0-9])", Opts, Budget);
	// our own sites are fine to share
	private static readonly Regex Ours = new(@"(?:^|\.)rophix\.lol(?:$|[/?#:])", Opts, Budget);

	private static readonly string[] NumberWords = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

	// digits in a token, digits or spelled out ("5five5", "fivefive"); -1 if the token isn't a number
	private static int Digits(string t, out bool plain)
	{
		plain = true;
		var count = 0;
		for (var i = 0; i < t.Length;)
		{
			if (char.IsAsciiDigit(t[i])) { count++; i++; continue; }
			if (t[i] == '+' && i == 0) { i++; plain = false; continue; }
			var w = NumberWords.FirstOrDefault(x => string.CompareOrdinal(t, i, x, 0, x.Length) == 0);
			if (w == null) return -1;
			count++; i += w.Length; plain = false;
		}
		return count;
	}

	// weights of what Contact finds; a phone number or an email alone is close to the 13+ threshold on purpose
	private const int WLink = 5, WInvite = 6, WEmail = 7, WPhone = 7, WHandle = 3, WTag = 5, WBuried = 5;

	private static void Contact(string n, List<Tok> toks, bool kid, List<Hit> hits)
	{
		void All(Regex rx, int w, string why, bool checkOurs = false)
		{
			foreach (Match m in rx.Matches(n))
			{
				if (checkOurs && Ours.IsMatch(m.Value.Replace(" ", ""))) continue;
				hits.Add(new Hit(m.Index, m.Index + m.Length, w, why));
			}
		}
		All(Url, WLink, "link", true); All(Domain, WLink, "link", true); All(DomainSpelled, WLink + 1, "link (disguised)");
		All(DomainSpaced, WLink + 1, "link (disguised)"); All(Invite, WInvite, "invite link"); All(Email, WEmail, "email");
		All(Handle, WHandle, "@handle"); All(Tag, WTag, "discord tag");

		// phone numbers: digit groups next to each other, "(555) 123-4567", "+1 555 123 4567", "five five five 1234"
		var threshold = kid ? 5 : 7;
		for (var i = 0; i < toks.Count; i++)
		{
			var t = n[toks[i].Start..toks[i].End].Trim('\'');
			var d = Digits(t, out var plain);
			if (d < 0)
			{
				// digits buried in a word: "call5551234567", "xx555123456xx"
				var buried = t.Count(char.IsAsciiDigit);
				if (buried >= threshold && buried > 0) hits.Add(new Hit(toks[i].Start, toks[i].End, WBuried, "number in a word"));
				continue;
			}
			var j = i; var total = d; var allPlain = plain;
			var sizes = new List<int> { t.Length }; var seps = new List<string>();
			while (j + 1 < toks.Count && Gap(n, toks[j].End, toks[j + 1].Start, 4))
			{
				var nt = n[toks[j + 1].Start..toks[j + 1].End];
				var nd = Digits(nt, out var np);
				if (nd < 0) break;
				seps.Add(n[toks[j].End..toks[j + 1].Start]);
				sizes.Add(nt.Length); total += nd; allPlain &= np; j++;
			}
			if (total >= threshold && (kid || !Amount(n[toks[i].Start..toks[j].End], sizes, seps, allPlain)))
				hits.Add(new Hit(toks[i].Start, toks[j].End, total >= 7 ? WPhone : 2, total >= 7 ? (allPlain ? "phone number" : "phone number (disguised)") : "number"));
			i = j;
		}
	}

	// 13+: a robux amount, a date or a score, not a phone number. 1000000, 1,000,000, 14/11/2026
	private static bool Amount(string s, List<int> sizes, List<string> seps, bool plain)
	{
		if (!plain) return false;
		if (sizes.Count == 1) return s.EndsWith("000");
		if (seps.All(x => x == ",") && sizes[0] <= 3 && sizes.Skip(1).All(x => x == 3)) return true;
		if (seps.All(x => x == "/") && sizes.Count <= 3) return true;
		return false;
	}

	// ---------------------------------------------------------------- output

	private static string Hashed(string text) => new(text.Select(c => c == '\n' ? '\n' : '#').ToArray());

	private static Result Score(string text, Norm norm, List<Hit> hits, int threshold, bool whole = true)
	{
		if (hits.Count == 0) return new Result(text, 0, threshold, false, Array.Empty<string>());
		// overlapping hits are one thing ("f u c k" caught as a word and as a split word): count it once, at its worst
		var score = 0; var reasons = new List<string>();
		var sorted = hits.Where(h => h.S >= 0 && h.E <= norm.From.Length && h.S < h.E).OrderBy(h => h.S).ThenByDescending(h => h.W).ToList();
		for (var i = 0; i < sorted.Count;)
		{
			var top = sorted[i]; var end = top.E; var j = i + 1;
			while (j < sorted.Count && sorted[j].S < end) { if (sorted[j].W > top.W) top = sorted[j]; end = Math.Max(end, sorted[j].E); j++; }
			score += top.W;
			reasons.Add(top.Why + " +" + top.W + ": " + text[norm.From[top.S]..norm.To[top.E - 1]]);
			i = j;
		}
		if (norm.Tricks > 0 && sorted.Any(h => h.Mask)) { score += 2; reasons.Add("unicode/invisible tricks +2"); }
		if (whole && score >= threshold) return new Result(Hashed(text), score, threshold, true, reasons);

		var mark = new bool[text.Length];
		foreach (var h in sorted.Where(h => h.Mask))
			for (var k = norm.From[h.S]; k < norm.To[h.E - 1]; k++) mark[k] = true;
		var sb = new StringBuilder(text.Length);
		for (var k = 0; k < text.Length; k++) sb.Append(mark[k] && text[k] != '\n' ? '#' : text[k]);
		return new Result(sb.ToString(), score, threshold, false, reasons);
	}
}

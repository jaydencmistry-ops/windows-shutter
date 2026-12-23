// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Text.RegularExpressions;

namespace Shutter.Core.Ai;

/// Text typed for the AI, and text it writes back to the person. The Mac's tidyAIText and
/// addressYou (Config.swift): change one, change both.
public static class AiText
{
    /// The longest explanation or request sent to the AI, so one request can't be made expensive.
    public const int Max = 1000;

    /// Typed text as the AI gets it: one paragraph, cut to length.
    public static string Tidy(string s)
    {
        s = s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        return s.Length > Max ? s[..Max] : s;
    }

    static readonly Dictionary<string, string> Verbs = new()
    {
        ["is"] = "are", ["was"] = "were", ["has"] = "have", ["does"] = "do", ["isn't"] = "aren't", ["wasn't"] = "weren't", ["hasn't"] = "haven't",
        ["doesn't"] = "don't", ["says"] = "say", ["seems"] = "seem", ["appears"] = "appear", ["needs"] = "need", ["wants"] = "want",
    };
    const string Who = @"\b([Tt]he|[Tt]his) (?:person|student|user)";
    const string Adverb = @"(?: (?:\w+ly|just|also|still|only))?";
    static readonly Regex About = new(@"\b(video|film|movie|show|story|article|book|novel|episode|essay|post|play) (about|where|in which|on|of)\b", RegexOptions.IgnoreCase);
    static readonly Regex Owner = new(Who + @"'s(?! (?:guide|manual|handbook|union|room)\b)");
    static readonly Regex Verb = new(Who + $"({Adverb}) ({string.Join("|", Verbs.Keys)})\\b(?!')");
    static readonly Regex Modal = new(Who + $@"(?={Adverb} (?:can|could|should|would|will|may|might|must|had|did|didn't|can't|cannot|won't|couldn't|to)\b)");
    static readonly Regex End = new("(?<!about |of |by |from )" + Who + "(?=[.,;!?]|$)");
    // After "and", "but" or a comma, "they" may well be the videos, so it stays.
    static readonly Regex They = new(@"(?<!and |but |because |since |, |[.!?] )\b(they|their|themselves)\b");

    /// The AI is told to write to people as "you". If it still writes "the student", this puts it right.
    /// Only shapes that are safe to swap: quotes, and sentences about a video or story, are left alone.
    public static string AddressYou(string text)
    {
        if (About.IsMatch(text)) return text;
        var changed = false;
        string Swap(string s, Regex re, Func<Match, string> make) => re.Replace(s, m =>
        {
            changed = true;
            var n = make(m);
            return char.IsUpper(m.Value[0]) ? char.ToUpperInvariant(n[0]) + n[1..] : n;
        });
        var parts = text.Replace('\u2019', '\'').Split('"');
        for (var i = 0; i < parts.Length; i += 2) // odd ones are inside quotes
        {
            var s = Swap(parts[i], Owner, _ => "your");
            changed = false; // "they" is only the reader if they were the subject, not just the owner of something
            s = Swap(s, Verb, m => $"you{m.Groups[2].Value} {Verbs[m.Groups[3].Value]}");
            s = Swap(s, Modal, _ => "you");
            s = Swap(s, End, _ => "you");
            if (changed) s = Swap(s, They, m => m.Value switch { "they" => "you", "their" => "your", _ => "yourself" });
            parts[i] = s;
        }
        return string.Join("\"", parts);
    }
}

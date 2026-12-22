using System;
namespace Endless { static class TypingTests {
    static int failures;
    static void Is(string typed, string word, string trailing) {
        Typing t = new Typing(); t.Reset(true, false); foreach (char c in typed) if (c == '<') t.Backspace(); else t.Type(c);
        Snapshot s = t.Take(); if (s.Word != word || (word != null && s.Trailing != trailing)) { failures++; Console.WriteLine("FAIL '" + typed + "' gave '" + s.Word + "' + '" + s.Trailing + "'"); }
    }
    static void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }
    static int Main() {
        Is("helo", "helo", ""); Is("say helo", "helo", ""); Is("helo ", "helo", " "); Is("helo, ", "helo", ", "); Is("helo  ", null, ""); Is("helo x<", "helo", " "); Is("helo <<", "hel", "");
        Is("(wrod", "wrod", ""); Is("well-knwon", "knwon", ""); Is("don't", "don't", ""); Is("привет", "привет", "");
        foreach (string s in new[] { "@some", ":smil", "/gif", "#gener", "example.co", "a_nam", "abc123de", "http://ab", "me@mai", "--fla", "C:\\Us", "someThing" }) Is("x " + s, null, "");
        Typing t = new Typing(); t.Reset(false, false); t.Type('l'); t.Type('o'); Snapshot q = t.Take(); Check(!q.Known, "unknown after a jump");
        t.Type('w'); t.Learn(q.Epoch, "say hel", false); Check(t.Take().Known && t.Take().Word == "hellow", "learns the text before and keeps newer keys");
        t.Reset(false, false); t.Learn(q.Epoch, "old", false); Check(!t.Take().Known, "ignores late answers");
        t.Type('a'); t.Learn(t.Take().Epoch, "", true); Check(t.Take().Word == null, "silent inside a word"); t.Type(' '); t.Type('t'); t.Type('e'); Check(t.Take().Word == "te", "back after a space");
        t.Reset(false, false); foreach (char c in "abc te") t.Type(c); Check(t.Take().Known && t.Take().Word == "te", "a space makes it known");
        t.Reset(true, false); foreach (char c in "becuse o") t.Type(c); q = t.Take(); Check(q.EarlierWord == "becuse" && q.EarlierTrailing == " o", "previous word stays fixable"); t.Replace("becuse o", "because o"); Check(t.EndsWith("because o"), "replace");
        Console.WriteLine(failures == 0 ? "PASS typing" : failures + " FAILED"); return failures;
    } } }

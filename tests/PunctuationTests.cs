// "typed" -> what it becomes; "!" marks fixes applied without asking.
using System;
namespace Endless { static class PunctuationTests {
    static int failures;
    static void Is(string typed, string want) { Mark m = Punctuation.Advise(typed); string got = m == null ? null : (m.Certain ? "!" : "") + typed.Substring(0, typed.Length - m.Old.Length) + m.Fresh;
        if (m != null && !typed.EndsWith(m.Old)) got = "Old does not match"; if (got != want) { failures++; Console.WriteLine("FAIL '" + typed + "' gave '" + got + "' expected '" + want + "'"); } }
    static int Main() {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Is("я думаю что ", "я думаю, что "); Is("я думаю что о", "я думаю, что о"); Is("хочу чтобы ", "!хочу, чтобы "); Is("не приду потому что ", "!не приду, потому что "); Is("хотел но ", "!хотел, но ");
        Is("человек который ", "человек, который "); Is("думаю що ", "думаю, що "); Is("хотів але ", "!хотів, але "); Is("не прийду тому що ", "!не прийду, тому що "); Is("людина яка ", "людина, яка "); Is("Я ДУМАЮ ЧТО ", "Я ДУМАЮ, ЧТО ");
        Is("i tried but i ", "!i tried, but i "); Is("I tried but I’m ", "!I tried, but I’m "); Is("i was tired so i ", "i was tired, so i ");
        foreach (string s in new[] { "что ", "потому что ", "думаю, что ", "ты что ", "за что ", "дом в котором ", "только потому что ", "для того чтобы ", "не что ", "everyone but i ", "all but ", "nothing but ", "even so i ", "сказал. Но ", "думаю Что ", "думаю что", "думаю новый ", "- но ", "", " " }) Is(s, null);
        Is("hello  ", "!hello. "); Is("how are you  ", "!how are you? "); Is("ok. what's up  ", "!ok. what's up? "); Is("why? because  ", "!why? because. "); Is("what a day  ", "!what a day. "); Is("whose  ", "!whose. "); Is("is it (really)  ", "!is it (really)? ");
        Is("почему ты молчишь  ", "!почему ты молчишь? "); Is("чи ти вдома  ", "!чи ти вдома? "); Is("десять  ", "!десять. "); Is("я дома  ", "!я дома. ");
        foreach (string s in new[] { "hello.  ", "hello   ", "hello,  ", "  ", ":)  ", "hello " }) Is(s, null);
        Console.WriteLine(failures == 0 ? "PASS punctuation" : failures + " FAILED"); return failures;
    } } }

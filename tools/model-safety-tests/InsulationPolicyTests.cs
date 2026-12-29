using VKiPT.Utilities;
using System.Globalization;
using static VKiPT.Utilities.InsulationPolicy;

internal static class InsulationPolicyTests
{
    static void Check(bool value, string description)
    {
        if (!value) throw new Exception("FAIL " + description);
        Console.WriteLine("PASS " + description);
    }

    static AutoInsRule Rule(string system, string pipe, double min, double max, string ins, double thick)
        => new AutoInsRule { System = system, PipeType = pipe, DMin = min, DMax = max, Insulation = ins, ThickMm = thick };

    internal static void Run()
    {
        var specific = Rule("Т3;Т4", "Сталь", 20, 50, "A", 10);
        var fallback = Rule("", "", 0, 10000, "B", 20);
        var list = new [] { specific, fallback };
        Check(specific.Matches("т3", "сталь", 19.995), "autoinsulation real abbreviations and inclusive 0.01mm diameter tolerance");
        Check(!specific.Matches("Т5", "Сталь", 40) && !specific.Matches("Т3", "ПП", 40), "wrong system or pipe type never matches");
        Check(!specific.Matches("Т3", "Сталь", 19.98), "diameter outside accepted tolerance doesn't match");
        Check(Resolve(list, new [] { ("Т3", "Сталь") }, 40, out bool conflict) == specific && !conflict,
            "explicit ordered specific rule chosen over fallback");
        Check(Resolve(new [] { fallback, specific }, new [] { ("Т3", "Сталь") }, 40, out conflict) == fallback && !conflict,
            "existing intentional first-row priority preserved");
        Check(Overlaps(list).SequenceEqual(new [] { (1, 2) }), "different wildcard/specific overlap reported with ordered row numbers");
        Check(Overlaps(new [] { specific, Rule("Т3", "Сталь", 40, 50, "a", 10) }).Count == 0,
            "equivalent overlapping outcomes aren't conflicts");
        Check(Overlaps(new [] { specific, Rule("Т3", "Сталь", 50, 80, "C", 10) }).Count == 1,
            "inclusive diameter boundary overlap is detected");
        Check(Overlaps(new [] { specific, Rule("Т5", "Сталь", 20, 50, "C", 10) }).Count == 0,
            "distinct system rows don't overlap");
        Check(Overlaps(new [] { specific, Rule("Т3", "ПП", 20, 50, "C", 10) }).Count == 0,
            "different pipe types don't overlap");
        Check(Resolve(list, new [] { ("Т3", "Сталь"), ("Т4", "Сталь") }, 40, out conflict) == specific && !conflict,
            "multi-system fitting with coherent independent outcomes allowed");
        Check(Resolve(list, new [] { ("Т3", "Сталь"), ("Т4", "ПП") }, 40, out conflict) == null && conflict,
            "mixed connected pipe-type outcomes safely skipped");
        Check(Resolve(list, new [] { ("Т5", "Сталь"), ("Т3", "Сталь") }, 40, out conflict) == null && conflict,
            "mixed connected system outcomes safely skipped regardless of connector order");
        Check(Resolve(new [] { specific }, new [] { ("Т3", "Сталь"), ("", "Сталь") }, 40, out conflict) == null && conflict,
            "missing rule for one of several contexts is not consent");
        Check(Resolve(list, new [] { ("", "Сталь"), ("Т5", "ПП") }, 40, out conflict) == fallback && !conflict,
            "explicit wildcard applies coherently to unknown systems");
        Check(Resolve(new [] { Rule("Т3", "", double.NaN, 100, "A", 10), fallback }, new [] { ("Т3", "Сталь") }, 40, out conflict) == null,
            "invalid stored rule fails closed rather than broadening or falling through");
        Check(!Rule("", "", 30, 20, "A", 10).Valid && !Rule("", "", 0, 20, "A", double.PositiveInfinity).Valid,
            "invalid bounds and infinite thickness rejected");
        Check(Systems(" Т3, Т4 ; т3 ").SequenceEqual(new [] { "Т3", "Т4" }), "model combined abbreviations tokenized and deduplicated");
        Check(DecideManual(false, false, 1, true, false, true) == ManualAction.Unchanged &&
            DecideManual(false, true, 1, true, false, true) == ManualAction.Unchanged,
            "manual identical insulation stays unchanged even in replacement mode");
        Check(DecideManual(false, false, 1, false, false, true) == ManualAction.Protected,
            "existing different insulation protected unless explicit replacement requested");
        Check(DecideManual(false, true, 1, false, false, true) == ManualAction.Replace,
            "explicit coherent replacement permitted");
        Check(DecideManual(false, true, 1, false, false, false) == ManualAction.Conflict &&
            DecideManual(true, false, 1, false, false, false) == ManualAction.Conflict,
            "partial system selection cannot destructively replace/remove fitting insulation");
        Check(DecideManual(false, true, 1, true, true, true) == ManualAction.Conflict,
            "conflicting matched rules skip rather than choose destructive first match");
        Check(DecideManual(false, false, 0, false, false, true) == ManualAction.Create &&
            DecideManual(true, false, 0, false, false, true) == ManualAction.Unchanged,
            "empty host creates once and repeated removal does nothing");
        Check(DecideManual(false,false,0,false,false,false)==ManualAction.Conflict, "partially selected fitting without existing insulation is not silently modified");
        var oldCulture = CultureInfo.CurrentCulture;
        string marker;
        try { CultureInfo.CurrentCulture = new CultureInfo("ru-RU"); marker = Marker("host", "ins", "type", 12.5); }
        finally { CultureInfo.CurrentCulture = oldCulture; }
        Check(Owned(marker, "host", "ins", "type", 12.5), "auto-created ownership roundtrip invariant across locale");
        Check(!Owned("", "host", "ins", "type", 12.5), "untagged legacy or manual insulation never owned");
        Check(!Owned(marker, "other-host", "ins", "type", 12.5) &&
            !Owned(marker, "host", "copied-ins", "type", 12.5), "copied host/insulation markers cannot authorize update");
        Check(!Owned(marker, "host", "ins", "new-type", 12.5) &&
            !Owned(marker, "host", "ins", "type", 20), "manual type/thickness changes invalidate automated ownership");
        Check(!Owned("v2\thost\tins\ttype\t12.5", "host", "ins", "type", 12.5) &&
            !Owned("v1\t\t\t\t12.5", "", "", "", 12.5), "unknown or malformed ownership records fail closed");
    }
}

using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>Barcode-scanner entry (#32) and the inactivity lock (#16).</summary>
[Collection("PersistentDatabase")]
public class BarcodeAndLockTests
{
    private static readonly DateTime T0 = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);

    private static string? Type(BarcodeScanBuffer b, string text, int msBetween, int msBeforeEnter)
    {
        var t = T0;
        foreach (var c in text) { b.Feed(c, t); t = t.AddMilliseconds(msBetween); }
        return b.Enter(t.AddMilliseconds(msBeforeEnter - msBetween));
    }

    [Fact]
    public void FastBurstEndingInEnter_IsAScan()
    {
        Assert.Equal("ACC-1001", Type(new BarcodeScanBuffer(), "ACC-1001", 8, 8));
    }

    [Fact]
    public void HumanTyping_IsNotAScan()
    {
        Assert.Null(Type(new BarcodeScanBuffer(), "ACC-1001", 180, 180));
    }

    [Fact]
    public void ShortBurst_OrPauseBeforeEnter_IsNotAScan()
    {
        Assert.Null(Type(new BarcodeScanBuffer(), "AB1", 5, 5));          // below the minimum length
        Assert.Null(Type(new BarcodeScanBuffer(), "ACC-1001", 5, 400));  // paused before Enter
    }

    [Fact]
    public void SlowCharactersBeforeAScan_AreDropped()
    {
        var b = new BarcodeScanBuffer();
        b.Feed('x', T0);
        b.Feed('y', T0.AddMilliseconds(500)); // a person typed these
        var t = T0.AddSeconds(2);
        foreach (var c in "LOT-77") { b.Feed(c, t); t = t.AddMilliseconds(6); }
        Assert.Equal("LOT-77", b.Enter(t));
    }

    [Theory]
    [InlineData("]C1ACC-1", new[] { "]C1ACC-1", "ACC-1" })]
    [InlineData("A12345B", new[] { "A12345B", "12345" })]
    [InlineData("  ACC-9 ", new[] { "ACC-9" })]
    public void Candidates_StripSymbologyWrappers(string scanned, string[] expected)
    {
        Assert.Equal(expected, BarcodeLookup.Candidates(scanned).ToArray());
    }

    [Fact]
    public void Resolve_FindsSpecimen_ThenPanelLot_ThenMrn()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("BC-100", "serum", null);
        iso.Db.UpdateSpecimenMrn("BC-100", "mrn-555");
        var inactive = iso.Db.AddPanel("Old copy", "LOT-42", "V", 3, null, false, isActive: false);
        var active = iso.Db.AddPanel("Panocell", "LOT-42", "V", 3, null, false, isActive: true);

        var s = BarcodeLookup.Resolve(iso.Db, "BC-100");
        Assert.Equal(BarcodeTargetKind.Specimen, s.Kind);
        Assert.Equal("BC-100", s.Value);

        var p = BarcodeLookup.Resolve(iso.Db, "ALOT-42B"); // Codabar guards around the lot
        Assert.Equal(BarcodeTargetKind.Panel, p.Kind);
        Assert.Equal(active, p.PanelId);  // the active copy wins over the inactive one
        Assert.NotEqual(inactive, p.PanelId);

        var m = BarcodeLookup.Resolve(iso.Db, "MRN-555");
        Assert.Equal(BarcodeTargetKind.Patient, m.Kind);

        var none = BarcodeLookup.Resolve(iso.Db, "NOPE-1");
        Assert.Equal(BarcodeTargetKind.None, none.Kind);
    }

    [Fact]
    public void Resolve_PrefersTheRawValue_SoAnAccessionStartingWithACodabarLetterStillMatches()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("A2024D", "serum", null);
        iso.Db.AddSpecimen("2024", "serum", null);
        Assert.Equal("A2024D", BarcodeLookup.Resolve(iso.Db, "A2024D").Value);
    }

    [Fact]
    public void Lock_AfterTheConfiguredIdleTime_AndNotWhenOff()
    {
        var l = new InactivityLock(T0);
        Assert.False(l.ShouldLock(T0.AddMinutes(14), 15));
        Assert.True(l.ShouldLock(T0.AddMinutes(15), 15));
        Assert.False(l.ShouldLock(T0.AddHours(10), 0)); // 0 = never

        l.Activity(T0.AddMinutes(10));
        Assert.False(l.ShouldLock(T0.AddMinutes(20), 15));
    }

    [Fact]
    public void WhileLocked_InputDoesNotExtendTheSession_AndUnlockRestartsTheClock()
    {
        var l = new InactivityLock(T0);
        l.Lock();
        l.Activity(T0.AddMinutes(30));
        Assert.Equal(T0, l.LastActivityUtc);
        Assert.False(l.ShouldLock(T0.AddMinutes(60), 15)); // already locked

        l.Unlock(T0.AddMinutes(61));
        Assert.False(l.IsLocked);
        Assert.False(l.ShouldLock(T0.AddMinutes(70), 15));
        Assert.True(l.ShouldLock(T0.AddMinutes(76), 15));
    }

    [Fact]
    public void LockSettings_AreClamped_AndTransferWithPreferences()
    {
        var s = LabSettings.CreateDefault();
        Assert.Equal(0, s.SessionLockMinutes); // off unless the lab turns it on
        s.SessionLockMinutes = 999;
        s.Clamp();
        Assert.Equal(InactivityLock.MaxMinutes, s.SessionLockMinutes);

        s.SessionLockMinutes = 10;
        s.SessionLockLocksWindows = true;
        var json = PreferenceTransfer.Export(s, DateTime.Now);
        Assert.Contains("\"sessionLockMinutes\": 10", json);

        var target = LabSettings.CreateDefault();
        var preview = PreferenceTransfer.Preview(json, target);
        Assert.Contains(preview.Changes, c => c.Name == "sessionLockMinutes" && c.After == "10");
        Assert.Contains(preview.Changes, c => c.Name == "sessionLockLocksWindows");
    }
}

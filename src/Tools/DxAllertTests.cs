// Prove dei lettori degli elenchi, dei contest e degli aggiornamenti: vengono da DXAllert e usano i campioni in Samples.
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DxStation.Core;
using DxStation.Core.Dx;

namespace DxStation.Tools;

/// <summary>Test dei parser sui campioni reali scaricati l'11/11/2026 (cartella Samples).</summary>
public class ParserTests
{
    private static readonly DateTime Now = new(2026, 11, 11, 19, 20, 0, DateTimeKind.Utc);

    private static string Sample(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Samples", name));

    private static DateTime D(int y, int m, int d) => new(y, m, d, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Ng3k_ParsesFeed()
    {
        var list = Ng3kSource.Parse(Sample("ng3k_adxo.xml"));
        Assert.True(list.Count > 50);

        var h44 = list.First(d => d.Callsign == "H44MS");
        Assert.Equal("Solomon Is", h44.EntityName);
        Assert.Equal(D(2026, 10, 3), h44.StartUtc);
        Assert.Equal(D(2026, 11, 20), h44.EndUtc);
        Assert.Equal("LoTW", h44.QslVia);
        Assert.Equal("80-10m", h44.Bands);
        Assert.Contains("FT8", h44.Modes);
        Assert.Contains("NG3K", h44.Sources);

        // Operazione elencata col solo prefisso "3B9": il nominativo vero è nel testo.
        Assert.Contains(list, d => d.Callsign == "3B9/M0CFW" && d.EntityName == "Rodrigues I");
        Assert.Contains(list, d => d.Callsign == "3B8/E70A" && d.EntityName == "Mauritius");
        Assert.Contains(list, d => d.Callsign == "ZD7WP");
        Assert.Contains(list, d => d.Callsign == "ZD7VJ");
        Assert.Contains(list, d => d.Callsign == "K6VHF/HR9");
        Assert.Contains(list, d => d.Callsign == "FS/DL1MGB");
        Assert.Contains(list, d => d.Callsign == "T88XM");
        Assert.DoesNotContain(list, d => d.Callsign is "E70A" or "3B9" or "ZD7");
        // A cavallo d'anno.
        var vp8 = list.First(d => d.Callsign == "VP8THW");
        Assert.Equal(D(2026, 12, 12), vp8.StartUtc);
        Assert.Equal(D(2027, 1, 2), vp8.EndUtc);
    }

    [Theory]
    [InlineData("Oct 3-Nov 20, 2026", "2026-10-03", "2026-11-20")]
    [InlineData("Nov 3-16, 2026", "2026-11-03", "2026-11-16")]
    [InlineData("Dec 12, 2026-Jan 2, 2027", "2026-12-12", "2027-01-02")]
    [InlineData("Dec 28-Jan 5, 2027", "2026-12-28", "2027-01-05")]
    [InlineData("Nov 15, 2026", "2026-11-15", "2026-11-15")]
    public void Ng3k_ParsesDateFormats(string text, string start, string end)
    {
        Assert.True(Ng3kSource.TryParseDates(text, out var s, out var e));
        Assert.Equal(start, s.ToString("yyyy-MM-dd"));
        Assert.Equal(end, e.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public void DxZone_ParsesJsonLd()
    {
        var list = DxZoneSource.Parse(Sample("dxzone_now.html"));
        Assert.Equal(13, list.Count);
        var kh8 = list.First(d => d.Callsign == "KH8A");
        Assert.Equal("American Samoa", kh8.EntityName);
        Assert.Equal(D(2026, 10, 30), kh8.StartUtc);
        Assert.Equal(D(2026, 11, 12), kh8.EndUtc);
        Assert.StartsWith("https://www.dxzone.com/events/dxpedition/", kh8.Url);

        Assert.Equal(8, DxZoneSource.Parse(Sample("dxzone_today.html")).Count);
        Assert.Empty(DxZoneSource.Parse("<html><body>nessun dato</body></html>"));
    }

    [Fact]
    public void Dx425_ParsesCalendar()
    {
        var list = Dx425Source.Parse(Sample("dx425_wcal.html"), Now);
        Assert.True(list.Count > 100);
        Assert.All(list, d => Assert.Contains("425 DX News", d.Sources));

        var kh8 = list.First(d => d.Callsign == "KH8A");
        Assert.Null(kh8.StartUtc);
        Assert.Equal(D(2026, 11, 12), kh8.EndUtc);
        Assert.Equal("American Samoa", kh8.EntityName);
        Assert.Equal("OC-045", kh8.Iota);
        Assert.False(kh8.IsSpecialEvent);

        // Più nominativi nella stessa riga.
        Assert.Contains(list, d => d.Callsign == "6W/I2YSB" && d.EntityName == "Senegal");
        Assert.Contains(list, d => d.Callsign == "6W/IK2HKT");
        var guinea = list.First(d => d.Callsign == "3X4U");
        Assert.Equal(D(2026, 11, 11), guinea.StartUtc);
        Assert.Equal(D(2026, 11, 23), guinea.EndUtc);

        Assert.True(list.First(d => d.Callsign == "CN1UNI").IsSpecialEvent);
        Assert.Equal(D(2027, 3, 26), list.First(d => d.Callsign == "VP0SG").EndUtc);
    }

    [Theory]
    [InlineData("till  08/11", null, "2026-11-08")]
    [InlineData("till  15/01 2027", null, "2027-01-15")]
    [InlineData("till  ??/01 2027", null, "2027-01-31")]
    [InlineData("till  December", null, "2026-12-31")]
    [InlineData("07/11-08/11", "2026-11-07", "2026-11-08")]
    [InlineData("15/11-28/02 2027", "2026-11-15", "2027-02-28")]
    [InlineData("05/02-04/05 2027", "2027-02-05", "2027-05-04")]
    [InlineData("November", "2026-11-01", "2026-11-30")]
    [InlineData("January     2027", "2027-01-01", "2027-01-31")]
    [InlineData("Jan-Mar     2027", "2027-01-01", "2027-03-31")]
    public void Dx425_ParsesPeriods(string text, string? start, string end)
    {
        Assert.True(Dx425Source.TryParsePeriod(text, Now, out var s, out var e));
        Assert.Equal(start, s?.ToString("yyyy-MM-dd"));
        Assert.Equal(end, e?.ToString("yyyy-MM-dd"));
    }

    [Fact]
    public void DxWorld_ParsesFeedTitles()
    {
        var list = DxWorldSource.Parse(Sample("dxworld_feed.xml"));
        Assert.Contains(list, d => d.Callsign == "PJ6/DL8DYL" && d.EntityName == "Saba");
        Assert.Contains(list, d => d.Callsign == "PJ6/DL9DRA");
        Assert.Contains(list, d => d.Callsign == "3X4U" && d.EntityName == "Guinea");
        // Le notizie generiche senza nominativo vengono scartate.
        Assert.DoesNotContain(list, d => d.Callsign.Contains("ON4UN"));
        Assert.All(list, d => Assert.StartsWith("https://www.dx-world.net/", d.Url));
    }

    [Fact]
    public void Merger_JoinsSameCallWithOverlappingDates()
    {
        var zone = DxZoneSource.Parse(Sample("dxzone_now.html"));
        var d425 = Dx425Source.Parse(Sample("dx425_wcal.html"), Now);
        var ng3k = Ng3kSource.Parse(Sample("ng3k_adxo.xml"));
        var world = DxWorldSource.Parse(Sample("dxworld_feed.xml"));
        var merged = DxpeditionMerger.Merge(new[] { zone, d425, ng3k, world });

        // KH8A è in tutte e quattro le fonti: una sola voce.
        var kh8 = Assert.Single(merged, d => d.Callsign == "KH8A");
        Assert.Equal(new[] { "DXZone", "425 DX News", "NG3K", "DX-World" }, kh8.Sources);
        Assert.Equal(D(2026, 10, 30), kh8.StartUtc);
        Assert.Equal("Club Log OQRS", kh8.QslVia);
        Assert.Equal("OC-045", kh8.Iota);

        // H44MS ha due periodi distinti (autunno 2026 e 2027): restano due voci.
        Assert.Equal(2, merged.Count(d => d.Callsign == "H44MS"));
        Assert.Equal(merged.Count, merged.Select(d => (d.Callsign, d.StartUtc, d.EndUtc)).Distinct().Count());
    }

    [Fact]
    public void Merger_KeepsNonOverlappingSeparate()
    {
        var a = new Dxpedition { Callsign = "T88XX", StartUtc = D(2026, 1, 1), EndUtc = D(2026, 1, 10), Sources = { "A" } };
        var b = new Dxpedition { Callsign = "t88xx", StartUtc = D(2026, 1, 8), EndUtc = D(2026, 1, 12), Sources = { "B" }, QslVia = "JA1XX" };
        var c = new Dxpedition { Callsign = "T88XX", StartUtc = D(2026, 6, 1), EndUtc = D(2026, 6, 5), Sources = { "B" } };
        var merged = DxpeditionMerger.Merge(new[] { new[] { a }, new[] { b, c } });
        Assert.Equal(2, merged.Count);
        Assert.Equal(new[] { "A", "B" }, merged[0].Sources);
        Assert.Equal("JA1XX", merged[0].QslVia);
        Assert.Equal(D(2026, 1, 10), merged[0].EndUtc); // vince la fonte con priorità più alta
    }

}

/// <summary>Regole delle date dei contest, confrontate con le date 2026 pubblicate da ARI e WA7BNM.</summary>
public class ContestTests
{
    private static ContestEvent Edition(string name, int year) =>
        ContestCatalog.All.Single(c => c.Name == name).Occurrences(year).Single();

    [Theory]
    [InlineData("ARI International DX Contest", 2026, 5, 2, 12)]   // "2 e 3 maggio" (ARI)
    [InlineData("Contest Sezioni ARI HF", 2026, 6, 13, 12)]        // "13 e 14 Giugno" (ARI)
    [InlineData("Contest ARI 40/80", 2026, 12, 12, 13)]            // "12 e 13 dicembre" (ARI)
    [InlineData("Alpe Adria VHF Contest", 2026, 8, 2, 6)]          // "domenica 2 agosto 2026" (ARI)
    [InlineData("LZ DX Contest", 2026, 11, 21, 12)]                // "21 - 22" novembre (calendario ARI, WA7BNM)
    [InlineData("JIDX SSB Contest", 2026, 11, 14, 7)]              // "14 - 15" novembre (calendario ARI)
    [InlineData("CQ Worldwide DX Contest, CW", 2026, 11, 28, 0)]   // "28 - 29" novembre (calendario ARI)
    public void AnnualRulesMatchPublishedDates(string name, int year, int month, int day, int hour)
    {
        var e = Edition(name, year);
        Assert.Equal(new DateTime(year, month, day, hour, 0, 0), e.StartUtc);
    }

    [Fact]
    public void LastFullWeekendSkipsSaturdayAtMonthEnd()
    {
        // Ottobre 2022 finisce di lunedì: ultimo fine settimana completo 29-30. Agosto 2026 finisce di lunedì 31: 29-30.
        Assert.Equal(new DateTime(2022, 10, 29), ContestDef.NthFullWeekend(2022, 10, -1));
        // Ottobre 2026 finisce di sabato 31: quel sabato non ha la domenica nel mese, quindi l'ultimo è il 24-25.
        Assert.Equal(new DateTime(2026, 10, 24), ContestDef.NthFullWeekend(2026, 10, -1));
        // Febbraio 2026: primo sabato 7 (domenica 1 febbraio non forma un fine settimana completo).
        Assert.Equal(new DateTime(2026, 2, 7), ContestDef.NthFullWeekend(2026, 2, 1));
    }

    [Fact]
    public void MonthlyVhfContestsUseWinterTimes()
    {
        var iac = ContestCatalog.All.Single(c => c.Name == "I.A.C. 144 MHz").Occurrences(2026).ToList();
        Assert.Equal(12, iac.Count);
        Assert.Equal(new DateTime(2026, 12, 1, 18, 0, 0), iac[11].StartUtc); // primo martedì, orario invernale
        Assert.Equal(new DateTime(2026, 6, 2, 17, 0, 0), iac[5].StartUtc);   // primo martedì, orario estivo
        Assert.Equal(TimeSpan.FromHours(4), iac[0].EndUtc - iac[0].StartUtc);
    }

    [Fact]
    public void Cq160StartsFridayEvening()
    {
        var e = Edition("CQ 160-Meter Contest, CW", 2027);
        Assert.Equal(DayOfWeek.Friday, e.StartUtc.DayOfWeek);
        Assert.Equal(22, e.StartUtc.Hour);
    }

    [Fact]
    public void ParsesWa7bnmIcs()
    {
        const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nDTSTART:20261121T120000Z\r\nDTEND:20261122T120000Z\r\n" +
                           "SUMMARY:LZ DX Contest\r\nDESCRIPTION:http://www.contestcalendar.com/weeklycont.php\r\n" +
                           "URL:http://www.contestcalendar.com/contestdetails.php?ref=187\r\nEND:VEVENT\r\n" +
                           "BEGIN:VEVENT\r\nDTSTART:20261123T000000Z\r\nDTEND:20261123T010000Z\r\nSUMMARY:K1USN Slow Speed\r\n Test\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var list = IcsParser.Parse(ics);
        Assert.Equal(2, list.Count);
        Assert.Equal(new IcsEvent("LZ DX Contest", new DateTime(2026, 11, 21, 12, 0, 0), new DateTime(2026, 11, 22, 12, 0, 0),
            "http://www.contestcalendar.com/contestdetails.php?ref=187"), list[0]);
        Assert.Equal("K1USN Slow SpeedTest", list[1].Summary);
    }

    [Fact]
    public void WeeklyFeedReplacesCatalogEditionAndKeepsArea()
    {
        var from = new DateTime(2026, 11, 20); var to = new DateTime(2026, 11, 24);
        var catalog = ContestCatalog.Between(from, to);
        Assert.Contains(catalog, e => e.Name == "LZ DX Contest");
        var weekly = new[]
        {
            new IcsEvent("LZ DX Contest", new DateTime(2026, 11, 21, 12, 0, 0), new DateTime(2026, 11, 22, 12, 0, 0), "http://x/lz"),
            new IcsEvent("K1USN Slow Speed Test", new DateTime(2026, 11, 23, 0, 0, 0), new DateTime(2026, 11, 23, 1, 0, 0), "http://x/k1usn"),
        };
        var merged = ContestCatalog.Merge(catalog, weekly);
        var lz = Assert.Single(merged, e => e.Name.Contains("LZ DX"));
        Assert.True(lz.FromWeeklyFeed);
        Assert.Equal(ContestRegion.Europa, lz.Region);
        Assert.Equal("http://lzdx.bfra.bg/rulesen.html", lz.Url);
        Assert.Equal(ContestRegion.Altro, Assert.Single(merged, e => e.Name.StartsWith("K1USN")).Region);
    }

    [Theory]
    [InlineData("ARRL Sweepstakes Contest, SSB", ContestRegion.Altro)]
    [InlineData("RSGB 1.8 MHz Contest", ContestRegion.Altro)]
    [InlineData("CQ Worldwide DX Contest, CW", ContestRegion.Mondo)]
    [InlineData("LZ DX Contest", ContestRegion.Europa)]
    public void LookupByNameOnlyWhenUnambiguous(string name, ContestRegion region) =>
        Assert.Equal(region, ContestCatalog.Lookup(name).Region);

    [Theory]
    [InlineData("CQ Worldwide DX Contest, CW", "CQ World-Wide DX Contest, CW", true)]
    [InlineData("CQ WW WPX Contest, SSB", "CQ WW WPX Contest, SSB", true)]
    [InlineData("CQ Worldwide DX Contest, CW", "CQ Worldwide DX Contest, SSB", false)]
    [InlineData("ARRL 10-Meter Contest", "ARRL 160-Meter Contest", false)]
    public void ComparesContestNames(string a, string b, bool same) => Assert.Equal(same, ContestCatalog.SameName(a, b));
}

/// <summary>Aggiornamenti dalle Release di GitHub.</summary>
public class UpdateTests
{
    private const string Url = "https://github.com/iu2bnl/DxStation/releases/download/v1.1.3/DxStation_setup.exe";

    private static string Release(string tag = "v1.1.3", string name = "DxStation_setup.exe", string url = Url,
        string digest = "sha256:ABCDEF", bool prerelease = false, long size = 123) => $$"""
        { "tag_name": "{{tag}}", "html_url": "https://github.com/iu2bnl/DxStation/releases/tag/{{tag}}",
          "draft": false, "prerelease": {{(prerelease ? "true" : "false")}}, "body": "Novità",
          "assets": [ { "name": "note.txt", "browser_download_url": "https://github.com/iu2bnl/DxStation/releases/download/x/note.txt" },
                      { "name": "{{name}}", "browser_download_url": "{{url}}", "size": {{size}}, "digest": "{{digest}}" } ] }
        """;

    [Fact]
    public void ReadsVersionInstallerAndDigest()
    {
        var u = ReleaseParser.Parse(Release())!;
        Assert.Equal(new Version(1, 1, 3), u.Version);
        Assert.Equal("DxStation_setup.exe", u.InstallerName);
        Assert.Equal(Url, u.InstallerUrl);
        Assert.Equal("abcdef", u.Sha256);
        Assert.Equal(123, u.InstallerSize);
    }

    [Theory]
    [InlineData("v1.2", 1, 2, 0)]
    [InlineData("1.1.3", 1, 1, 3)]
    [InlineData("DxStation 2.0.1", 2, 0, 1)]
    public void ParsesTags(string tag, int a, int b, int c) => Assert.Equal(new Version(a, b, c), ReleaseParser.ParseVersion(tag));

    [Fact]
    public void IgnoresPrereleasesForeignHostsAndOtherFiles()
    {
        Assert.Null(ReleaseParser.Parse(Release(prerelease: true)));
        Assert.Null(ReleaseParser.Parse(Release(url: "https://example.com/iu2bnl/DxStation/releases/download/v1.1.3/DxStation_setup.exe")));
        Assert.Null(ReleaseParser.Parse(Release(url: "https://github.com/altro/DxStation/releases/download/v1.1.3/DxStation_setup.exe")));
        Assert.Null(ReleaseParser.Parse(Release(name: "setup.exe")));
    }

    [Fact]
    public void EachSystemTakesItsOwnFile()
    {
        const string zip = "https://github.com/iu2bnl/DxStation/releases/download/v1.1.3/DxStation-mac-arm64.zip";
        // release con i due file: Windows prende l'installer, il Mac lo zip
        var both = Release().Replace("\"assets\": [", $$"""
            "assets": [ { "name": "DxStation-mac-arm64.zip", "browser_download_url": "{{zip}}", "size": 9, "digest": "sha256:FF" },
            """);
        Assert.Equal("DxStation_setup.exe", ReleaseParser.Parse(both, mac: false)!.InstallerName);
        var m = ReleaseParser.Parse(both, mac: true)!;
        Assert.Equal(("DxStation-mac-arm64.zip", zip, "ff", 9L), (m.InstallerName, m.InstallerUrl, m.Sha256, m.InstallerSize));
        // release senza lo zip: il Mac non trova niente da installare
        Assert.Null(ReleaseParser.Parse(Release(), mac: true));
        // senza impronta SHA-256 il Mac non sostituisce l'app
        Assert.Null(ReleaseParser.Parse(Release(name: "DxStation-mac-arm64.zip", url: zip, digest: ""), mac: true));
        Assert.NotNull(ReleaseParser.Parse(Release(name: "DxStation-mac-arm64.zip", url: zip), mac: true));
    }

    [Fact]
    public async Task OnlyNewerVersionsAreOffered()
    {
        var svc = new UpdateService(new HttpClient(new Stub(Encoding.UTF8.GetBytes(Release()))));
        Assert.NotNull(await svc.CheckAsync(new Version(1, 1, 2, 0), default));
        Assert.Null(await svc.CheckAsync(new Version(1, 1, 3, 0), default));
    }

    [Fact]
    public async Task DownloadIsVerifiedWithSha256()
    {
        var data = Encoding.ASCII.GetBytes("installer");
        var sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var svc = new UpdateService(new HttpClient(new Stub(data)));
        var good = new UpdateInfo(new Version(1, 1, 3), "v1.1.3", "", "", "DxStation_setup.exe", Url, data.Length, sha);
        var path = await svc.DownloadAsync(good, null, default);
        Assert.Equal(data, await File.ReadAllBytesAsync(path));
        File.Delete(path);

        await Assert.ThrowsAsync<InvalidDataException>(() => svc.DownloadAsync(good with { Sha256 = new string('0', 64) }, null, default));
        Assert.False(File.Exists(path));
    }

    private sealed class Stub(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }
}

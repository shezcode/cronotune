using System.CommandLine;
using Cronotune.Tools.Csv;
using Cronotune.Tools.Deezer;
using Cronotune.Tools.MusicBrainz;
using Cronotune.Tools.Spotify;
using Cronotune.Tools.Wikidata;
using Cronotune.Tools.Tests.TestInfrastructure;

namespace Cronotune.Tools.Tests.Commands;

public sealed class ImportCommandTests : IDisposable
{
    private const string Header =
        "Track URI,ISRC,Track Name,Album Name,Artist Name(s),Release Date,Duration (ms),Popularity,Explicit,Added By,Added At,"
        + "Genres,Record Label,Danceability,Energy,Key,Loudness,Mode,Speechiness,Acousticness,Instrumentalness,Liveness,Valence,"
        + "Tempo,Time Signature";

    private readonly string _directory = Directory.CreateTempSubdirectory("cronotune-import-").FullName;
    private readonly StubHttpHandler _http = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    private string ScrapedPath => Path.Combine(_directory, "pl1.csv");

    [Fact]
    public async Task Import_OfAnExportifyFile_WritesTheScrapedCsvThatMatchReads()
    {
        // Exportify writes a byte order mark, quotes text fields and joins artists with ';'.
        var export = WriteExport(
            "﻿" + Header,
            """spotify:track:4u7EnebtmKWzUH433cf5Qv,GBUM71029604,"Bohemian Rhapsody - Remastered 2011","A Night At The Opera","Queen",1975-10-31,354320,80,false,me,2026-05-23T10:33:53Z,"rock","EMI",0.4,0.4,0,-9,0,0.05,0.3,0,0.3,0.2,71,4""",
            """"spotify:track:1or7R43FPk2oyNed5oTeOJ,ES5079700332,"Hello, ""Goodbye""","Album","Queen;David Bowie",1981,248000,42,false,me,2026-05-23T10:33:53Z,"","",0,0,0,0,0,0,0,0,0,0,0,4"""",
            """spotify:local:Me:Demo:My+Demo:120,,"My Demo","","Me",,120000,0,false,me,2026-05-23T10:33:53Z,"","",0,0,0,0,0,0,0,0,0,0,0,4""");

        var exitCode = await RunAsync("import", export, "--out", ScrapedPath);

        Assert.True(exitCode == 0, _error.ToString());
        var tracks = await ScrapedTracksCsv.ReadAsync(ScrapedPath, CancellationToken.None);
        Assert.Equal(
            [
                new ScrapedTrack("4u7EnebtmKWzUH433cf5Qv", "Bohemian Rhapsody - Remastered 2011", "Queen", "1975-10-31", 354_320),
                new ScrapedTrack("1or7R43FPk2oyNed5oTeOJ", "Hello, \"Goodbye\"", "Queen", "1981", 248_000),
            ],
            tracks);
        Assert.Contains("2 tracks (1 skipped)", _output.ToString());
    }

    [Fact]
    public async Task Import_OfAFileThatIsNotAnExportifyExport_SaysWhichColumnIsMissing()
    {
        var export = WriteExport("id,title,artist", "abc,Song,Someone");

        var exitCode = await RunAsync("import", export, "--out", ScrapedPath);

        Assert.Equal(1, exitCode);
        Assert.Contains("Track URI", _error.ToString());
        Assert.False(File.Exists(ScrapedPath));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string WriteExport(params string[] lines)
    {
        var path = Path.Combine(_directory, "export.csv");
        File.WriteAllLines(path, lines);
        return path;
    }

    private Task<int> RunAsync(params string[] args)
    {
        var http = new HttpClient(_http);
        var root = SeederCommandLine.Create(
            new SpotifyAuthorizer(http, SpotifyFakes.Options(), new FakeAuthorizationCodeReceiver()),
            new SpotifyPlaylistReader(http),
            new DeezerClient(http),
            new MusicBrainzClient(http),
            new WikidataClient(http),
            () => throw new InvalidOperationException("only seed uses the database"));
        return root.Parse(args).InvokeAsync(new InvocationConfiguration { Output = _output, Error = _error });
    }
}

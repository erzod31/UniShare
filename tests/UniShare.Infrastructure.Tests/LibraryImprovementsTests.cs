using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using UniShare.Application;
using UniShare.Infrastructure;

namespace UniShare.Infrastructure.Tests;

public sealed class LibraryImprovementsTests : IDisposable
{
    private static readonly string[] CaptureTags = ["dev", "dotnet"];
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"unishare-imp-{Guid.NewGuid():N}");

    public LibraryImprovementsTests()
    {
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public async Task TagFilteringSortingFavoriteToggleAndDuplicateLookupWorkEndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        var repository = new SqliteLibraryRepository(Path.Combine(_root, "library.db"));
        var blobs = new FileBlobStore(_root);
        var library = new LibraryService(repository, blobs, TimeProvider.System);
        await library.InitializeAsync(ct);

        var first = await library.CreateAsync(new CreateItemRequest(
            "Zeta Article",
            "https://example.org/article?utm_source=test",
            null,
            Tags: ["IA", "Lectura"],
            Collections: ["Tecnología"]), ct);
        await Task.Delay(25, ct);
        var second = await library.CreateAsync(new CreateItemRequest(
            "Alpha Guide",
            "https://example.org/guide",
            null,
            Tags: ["IA"],
            Collections: ["Referencias"]), ct);

        // Duplicate detection matches canonical URL (ignoring tracking params)
        var duplicate = await library.FindActiveByUrlAsync("https://example.org/article", ct);
        Assert.NotNull(duplicate);
        Assert.Equal(first.Id, duplicate.Id);

        // Tag listing returns counts sorted by usage
        var tags = await library.ListTagsAsync(ct);
        Assert.Equal(2, tags.Count);
        Assert.Equal("IA", tags[0].Name);
        Assert.Equal(2, tags[0].ItemCount);

        // Filtering by tag
        var lecturaOnly = await library.SearchAdvancedAsync(new ItemSearchOptions(Tag: "Lectura"), ct);
        Assert.Single(lecturaOnly);
        Assert.Equal(first.Id, lecturaOnly[0].Id);

        // Sorting by TitleAsc and TitleDesc
        var asc = await library.SearchAdvancedAsync(new ItemSearchOptions(SortOrder: ItemSortOrder.TitleAsc), ct);
        Assert.Equal([second.Id, first.Id], asc.Select(i => i.Id).ToArray());

        var desc = await library.SearchAdvancedAsync(new ItemSearchOptions(SortOrder: ItemSortOrder.TitleDesc), ct);
        Assert.Equal([first.Id, second.Id], desc.Select(i => i.Id).ToArray());

        // 1-click favorite toggle
        var fav = await library.SetFavoriteAsync(first.Id, true, ct);
        Assert.True(fav.Favorite);
        var unfav = await library.SetFavoriteAsync(first.Id, false, ct);
        Assert.False(unfav.Favorite);
    }

    [Fact]
    public async Task DirectSyncServerExposesTaxonomyLookupAndCaptureTags()
    {
        var ct = TestContext.Current.CancellationToken;
        var repository = new SqliteLibraryRepository(Path.Combine(_root, "library.db"));
        var blobs = new FileBlobStore(_root);
        var library = new LibraryService(repository, blobs, TimeProvider.System);
        var backup = new PortableBackupService(_root);
        var sync = new PortableSyncService(_root, backup, blobs);
        await library.InitializeAsync(ct);

        var port = Random.Shared.Next(51000, 58000);
        await using var server = new DirectSyncServer(_root, backup, sync, port: port, library: library);
        await server.StartAsync(ct);

        using var http = new HttpClient { BaseAddress = new Uri(server.Configuration.LocalAddress) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Configuration.PairingKey);

        // Capture via API with tags + collection
        var captureResponse = await http.PostAsJsonAsync("/api/v1/capture", new
        {
            url = "https://example.com/post/123",
            title = "Post 123",
            collection = "Inbox",
            tags = CaptureTags,
            saveOffline = false,
        }, ct);
        Assert.Equal(System.Net.HttpStatusCode.Created, captureResponse.StatusCode);

        // Taxonomy endpoint returns collections and tags
        var taxonomy = await http.GetFromJsonAsync<JsonElement>("/api/v1/taxonomy", ct);
        var collections = taxonomy.GetProperty("collections").EnumerateArray().Select(e => e.GetString()).ToArray();
        var tags = taxonomy.GetProperty("tags").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains("Inbox", collections);
        Assert.Contains("dev", tags);
        Assert.Contains("dotnet", tags);

        // Lookup endpoint detects the saved URL
        var lookup = await http.GetFromJsonAsync<JsonElement>("/api/v1/lookup?url=https%3A%2F%2Fexample.com%2Fpost%2F123", ct);
        Assert.True(lookup.GetProperty("exists").GetBoolean());
        Assert.Equal("Post 123", lookup.GetProperty("title").GetString());

        // Lookup returns false for unknown URL
        var missing = await http.GetFromJsonAsync<JsonElement>("/api/v1/lookup?url=https%3A%2F%2Fexample.com%2Fother", ct);
        Assert.False(missing.GetProperty("exists").GetBoolean());
    }

    [Fact]
    public async Task PurgeDeletedPropagatesOnlyToTrashedItemsOnPeer()
    {
        var ct = TestContext.Current.CancellationToken;
        var rootA = Path.Combine(_root, "peerA");
        var rootB = Path.Combine(_root, "peerB");
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);

        var repoA = new SqliteLibraryRepository(Path.Combine(rootA, "library.db"));
        var libA = new LibraryService(repoA, new FileBlobStore(rootA), TimeProvider.System);
        var backupA = new PortableBackupService(rootA);
        var syncA = new PortableSyncService(rootA, backupA, new FileBlobStore(rootA));
        await libA.InitializeAsync(ct);

        var repoB = new SqliteLibraryRepository(Path.Combine(rootB, "library.db"));
        var libB = new LibraryService(repoB, new FileBlobStore(rootB), TimeProvider.System);
        var backupB = new PortableBackupService(rootB);
        var syncB = new PortableSyncService(rootB, backupB, new FileBlobStore(rootB));
        await libB.InitializeAsync(ct);

        var trashedItem = await libA.CreateAsync(new CreateItemRequest(
            "To purge", "https://example.org/purge-me", null), ct);
        var restoredItem = await libA.CreateAsync(new CreateItemRequest(
            "Keep restored", "https://example.org/keep-me", null), ct);

        // Initial sync A -> B
        var initialPkg = Path.Combine(_root, "initial.zip");
        await backupA.ExportAsync(initialPkg, ct);
        await syncB.ImportAsync(initialPkg, ct);

        // Delete both on A and purge both on A
        var now = DateTimeOffset.UtcNow;
        await repoA.SetDeletedAsync(trashedItem.Id, true, now, ct);
        await repoA.SetDeletedAsync(restoredItem.Id, true, now, ct);

        // Trash pkg syncs deletion of trashedItem to B (simulate B also having trashedItem in trash while restoredItem stays active)
        await repoB.SetDeletedAsync(trashedItem.Id, true, now, ct);

        await repoA.PurgeDeletedAsync([trashedItem.Id, restoredItem.Id], now, ct);
        var purgePkg = Path.Combine(_root, "purge.zip");
        await backupA.ExportAsync(purgePkg, ct);

        var summary = await syncB.ImportAsync(purgePkg, ct);
        Assert.Equal(1, summary.PurgedItems);
        Assert.Null(await libB.GetAsync(trashedItem.Id, ct));
        Assert.NotNull(await libB.GetAsync(restoredItem.Id, ct));

        _ = syncA;
        _ = backupB;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}

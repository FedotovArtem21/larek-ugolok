using System.Text.Json;

namespace Larek;

public sealed class GameStore
{
    private readonly object gate = new();
    private readonly string path;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public GameStore(IWebHostEnvironment environment, IConfiguration config)
        : this(config["Game:SavePath"] ?? Path.Combine(environment.ContentRootPath, "save", "game.json"))
    {
    }

    internal GameStore(string savePath) => path = Path.GetFullPath(savePath);

    public void ResetProgress()
    {
        lock (gate)
            Save(Game.Create());
    }

    public Game Read(out IdleResult? idleResult)
    {
        lock (gate)
        {
            var game = Load();
            idleResult = game.AdvanceIdle(DateTimeOffset.UtcNow);
            if (idleResult is not null)
                Save(game);
            return game;
        }
    }

    public (Game Game, IdleResult? Update) Change(Action<Game, DateTimeOffset> action)
    {
        lock (gate)
        {
            var game = Load();
            var now = DateTimeOffset.UtcNow;
            var update = game.AdvanceIdle(now);
            action(game, now);
            Save(game);
            return (game, update);
        }
    }

    private Game Load()
    {
        if (!File.Exists(path))
        {
            var game = Game.Create();
            Save(game);
            return game;
        }

        Game saved;
        using (var stream = File.OpenRead(path))
            saved = JsonSerializer.Deserialize<Game>(stream, Options)
                ?? throw new InvalidDataException("Пустое сохранение.");
        bool migrated = saved.AutoSupplyAccess is null;
        if (migrated)
            saved.AutoSupplyAccess = saved.AutoSupplyUnlocked;
        if (saved.RefreshShortageLocks() || migrated)
            Save(saved);
        return saved;
    }

    private void Save(Game game)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, game, Options);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}

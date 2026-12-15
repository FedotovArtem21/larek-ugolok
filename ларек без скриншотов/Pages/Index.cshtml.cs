using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Larek.Pages;

public class IndexModel(GameStore store) : PageModel
{
    [BindProperty(SupportsGet = true)] public int ShopId { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? ViewName { get; set; } = "overview";
    [BindProperty(SupportsGet = true)] public string? Query { get; set; }
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public string? Type { get; set; }
    [BindProperty(SupportsGet = true)] public int? FromDay { get; set; }
    [BindProperty(SupportsGet = true)] public int? ToDay { get; set; }
    [BindProperty(SupportsGet = true)] public int PageNumber { get; set; } = 1;
    [TempData] public string? Notice { get; set; }
    [TempData] public string? Error { get; set; }
    [TempData] public bool ShelfFeedback { get; set; }
    [TempData] public bool PayoutFeedback { get; set; }

    public Game Game { get; private set; } = null!;
    public Shop Shop { get; private set; } = null!;
    public IdleResult? IdleUpdate { get; private set; }
    public Product[] Products { get; private set; } = [];
    public Entry[] Rows { get; private set; } = [];
    public Entry[] Period { get; private set; } = [];
    public int PageCount { get; private set; }
    public decimal FilteredTotal { get; private set; }
    public int FilteredCount { get; private set; }
    public const int PageSize = 20;
    public static string Money(decimal value) =>
        $"{value.ToString(value == decimal.Truncate(value) ? "N0" : "N2", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"))} ₽";
    public static string ProductName(int? id) => id is int value ? Game.Catalog[value].Name : "—";

    public void OnGet()
    {
        Game = store.Read(out var idleUpdate);
        IdleUpdate = idleUpdate;
        Shop = Game.Shops.Find(x => x.Id == ShopId) ?? Game.Shops[0];
        ShopId = Shop.Id;
        if (ViewName is not ("overview" or "journal" or "automation" or "demand" or "inventory" or "settings"))
            ViewName = "overview";
        string search = Query?.Trim() ?? "";
        Products = Game.Catalog.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrEmpty(Category) || p.Category == Category)).ToArray();

        Period = Game.Ledger.Where(x => x.Shop == ShopId
            && (!FromDay.HasValue || x.Day >= FromDay)
            && (!ToDay.HasValue || x.Day <= ToDay)).ToArray();
        var filtered = Period.Where(x => (string.IsNullOrEmpty(Type) || x.Type == Type)
            && (ProductName(x.Product).Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.Detail.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
        FilteredTotal = filtered.Sum(entry => entry.Amount);
        FilteredCount = filtered.Length;
        PageCount = Math.Max(1, (filtered.Length + PageSize - 1) / PageSize);
        PageNumber = Math.Clamp(PageNumber, 1, PageCount);
        Rows = filtered.Reverse().Skip((PageNumber - 1) * PageSize).Take(PageSize).ToArray();
    }

    public JsonResult OnGetIdle()
    {
        var game = store.Read(out var update);
        Response.Headers.CacheControl = "no-store";
        return new JsonResult(Status(game, update));
    }

    private object Status(Game game, IdleResult? update)
    {
        var shop = game.Shops.Find(x => x.Id == ShopId) ?? game.Shops[0];
        var lastDay = game.Days.LastOrDefault(x => x.Shop == shop.Id);
        return new
        {
            game.Day,
            remaining = RemainingSeconds(game),
            cash = Money(game.Cash),
            rawCash = game.Cash,
            expansionShortfall = Money(game.ExpansionCashShortfall),
            expansionFunded = game.ExpansionCashShortfall == 0,
            secondShopMissing = game.Stage < 2 ? "" : string.Join(", ", game.MissingProducts(game.Shops[1]).Select(product => product.Name)),
            availableWithdrawal = Money(game.AvailableWithdrawal),
            canWithdraw = game.AvailableWithdrawal > 0,
            ownerWithdrawn = Money(game.OwnerWithdrawn),
            lastShiftRevenue = Money(game.LastShiftRevenue),
            stock = shop.Stock,
            purchases = game.PreviewPurchases(shop.Id),
            shortages = GetShortages(game),
            shortageIncident = game.ShortageIncident,
            game.CanUpgrade,
            lastDay,
            update
        };
    }

    private object[] GetShortages(Game game) => game.Shops.Where(shop => game.ShortageLocks.Contains(shop.Id))
        .Select(shop => new
        {
            shop.Name,
            products = string.Join(", ", game.MissingProducts(shop).Select(product => product.Name)),
            url = Url.Page("/Index", pageHandler: null, values: new { shopId = shop.Id },
                protocol: null, host: null, fragment: "shelf")
        }).ToArray();

    public static double? RemainingSeconds(Game game) => game.NextDayAt is DateTimeOffset due
        ? Math.Clamp((due - DateTimeOffset.UtcNow).TotalSeconds, 0, Game.SecondsPerDay)
        : null;

    public IActionResult OnPost(string action, int productId, int quantity, int threshold, bool enabled, int days, string? amount)
    {
        bool trade = action is "buy" or "sell";
        bool inlineTrade = trade && Request.Headers.Accept.ToString() == "application/json";
        string? notice = null;
        string? error = null;
        Game? changedGame = null;
        IdleResult? elapsed = null;
        try
        {
            if (!ModelState.IsValid)
                throw new GameRuleException("Проверь числовые поля формы.");

            if (action == "resetProgress")
            {
                store.ResetProgress();
                ShopId = 1;
                notice = "Прогресс сброшен. Новая игра готова.";
            }
            else
            {
                (changedGame, elapsed) = store.Change((game, now) =>
                {
                    var shop = game.Shops.Find(x => x.Id == ShopId)
                        ?? throw new GameRuleException("Такой торговой точки нет.");

                    if (action is "buy" or "sell" or "rule" or "unlock" && (productId < 0 || productId >= Game.Catalog.Length))
                        throw new GameRuleException("Выбери товар из каталога.");

                    switch (action)
                    {
                        case "saveGame":
                            notice = "Игра сохранена.";
                            break;
                        case "withdraw":
                            if (!decimal.TryParse(amount, System.Globalization.NumberStyles.AllowDecimalPoint,
                                    System.Globalization.CultureInfo.InvariantCulture, out decimal payout))
                                throw new GameRuleException("Введи сумму выплаты.");
                            game.Withdraw(shop, payout);
                            notice = $"Владелец получил {Money(payout)}.";
                            break;
                        case "unlock":
                            game.Unlock(shop, Game.Catalog[productId]);
                            notice = $"Товар «{Game.Catalog[productId].Name}» открыт. На полке первые 4 шт.";
                            break;
                        case "boostSales":
                        case "boostSupply":
                        case "boostAds":
                            game.BuyBoost(shop, action switch
                            {
                                "boostSales" => BoostKind.Sales,
                                "boostSupply" => BoostKind.Supply,
                                _ => BoostKind.Advertising
                            });
                            notice = "Улучшение куплено из общей кассы.";
                            break;
                        case "unlockAutoSupply":
                            game.UnlockAutoSupply(shop);
                            notice = "Автопоставка открыта для всех торговых точек. Теперь можно настроить правила.";
                            break;
                        case "idleStart":
                            game.StartIdle(now);
                            notice = "Смена открыта. Покупатели будут приходить сами.";
                            break;
                        case "idlePause":
                            game.PauseIdle();
                            notice = "Смены на паузе.";
                            break;
                        case "starterRules":
                            game.EnableStarterRules(shop);
                            notice = "Автопоставки включены для товаров без своего правила.";
                            break;
                        case "buy":
                            bool wasBlocked = game.ShortageLocks.Count > 0;
                            game.Buy(shop, Game.Catalog[productId], quantity);
                            notice = wasBlocked && game.ShortageLocks.Count == 0
                                ? "Все отсутствующие товары пополнены. Смену можно открыть на «Улице»."
                                : $"Куплено · {Game.Catalog[productId].Name}, {quantity} шт. Из кассы списано {Money(Game.Catalog[productId].Cost * quantity)}.";
                            break;
                        case "sell":
                            game.Sell(shop, Game.Catalog[productId], quantity);
                            notice = $"Ручная продажа записана. В кассу поступило {Money(Game.Catalog[productId].ManualSalePrice * quantity)}.";
                            break;
                        case "upgrade":
                            game.Upgrade(shop);
                            notice = $"Новый этап — {game.StageName}.";
                            break;
                        case "simulate":
                            int played = game.Simulate(days);
                            notice = $"Проведено смен: {played} из {days}. Продажи и автозаказы доступны в журнале.";
                            break;
                        case "rule":
                            game.SetRule(shop, Game.Catalog[productId], enabled, threshold, quantity);
                            notice = enabled ? "Правило сохранено." : "Правило отключено.";
                            break;
                        case "reset":
                            game.ResetAdaptation();
                            notice = "Веса спроса во всех точках снова равны 100%.";
                            break;
                        default:
                            throw new GameRuleException("Неизвестное действие.");
                    }
                });
            }
        }
        catch (GameRuleException exception)
        {
            error = exception.Message;
        }
        catch (IOException)
        {
            notice = null;
            error = "Не удалось записать прогресс. Проверь доступ к папке сохранения.";
        }

        if (inlineTrade)
            return new JsonResult(new { notice, error, state = changedGame is null ? null : Status(changedGame, elapsed) });

        Notice = notice;
        Error = error;
        ShelfFeedback = trade || action == "unlock";
        PayoutFeedback = action == "withdraw";
        if (PayoutFeedback)
            return RedirectToPage("/Index", pageHandler: null, routeValues: new { ShopId, ViewName }, fragment: "owner-payout");
        if (ShelfFeedback)
            return RedirectToPage("/Index", pageHandler: null,
                routeValues: new { ShopId, Query, Category }, fragment: "shelf");

        return RedirectToPage(new { ShopId, ViewName });
    }
}

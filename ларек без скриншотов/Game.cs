namespace Larek;

public record Product(int Id, string Name, string Category, string Icon, int Cost, int Price, int Demand)
{
    public decimal ManualSalePrice => Cost * 0.40m;
}
public record Entry(int Id, int Day, int Shop, string Type, int? Product, int Units, decimal Amount,
    decimal CashAfter, int? StockAfter, string Detail);
public record SupplyRule(int Product, int Threshold, int Quantity);
public record DemandChange(int Day, int Shop, int Product, int Before, int After, int Requested, int Sold);
public record DayResult(int Day, int Shop, int Buyers, int Served, int MissingUnits);
public record IdleResult(int Days, decimal Revenue, decimal SupplyCost, int Customers, long SkippedDays);
public record Shop(int Id, string Name, int[] Stock, int[] Weights, List<SupplyRule> Rules);
public enum BoostKind { Sales, Supply, Advertising }

public sealed class Game
{
    public const int OpeningCash = 5000;
    public const int InitialWeight = 100;
    public const int SecondsPerDay = 15;
    public const int MaxIdleDays = 120;
    public const int StarterThreshold = 6;

    public const int NewShopStarterStock = 8;
    public const int MaxBoostLevel = 10;
    public const int BoostStep = 3;
    public const int AutoSupplyUnlockPrice = 8000;
    private const int InitialProducts = 2;
    private const int UnlockStock = 4;
    private const string ManualSaleDetail = "Продажа вручную";
    private static readonly int[] UnlockPrices = [0, 0, 1000, 3100, 1800, 2700];
    public static readonly Product[] Catalog =
    [
        new(0, "Кофе", "Напитки", "☕", 90, 189, 3),
        new(1, "Лимонад", "Напитки", "🥤", 72, 180, 3),
        new(2, "Круассан", "Выпечка", "🥐", 68, 183, 3),
        new(3, "Печенье", "Выпечка", "🍪", 49, 173, 2),
        new(4, "Яблоко", "Фрукты", "🍎", 34, 166, 2),
        new(5, "Банан", "Фрукты", "🍌", 38, 172, 2)
    ];

    public decimal Cash { get; set; } = OpeningCash;
    public int Day { get; set; } = 1;
    public int Stage { get; set; }
    // Older saves already had access to the full catalog.
    public int OpenProducts { get; set; } = Catalog.Length;
    public int SalesBoost { get; set; }
    public int SupplyBoost { get; set; }
    public int AdvertisingLevel { get; set; }
    public bool? AutoSupplyAccess { get; set; }
    public int AdaptationStarted { get; set; } = 1;
    public DateTimeOffset? NextDayAt { get; set; }
    public HashSet<int> ShortageLocks { get; set; } = [];
    public Guid ShortageIncident { get; set; }
    public List<Shop> Shops { get; set; } = [NewShop(1, "У сквера")];
    public List<Entry> Ledger { get; set; } = [];
    public List<DemandChange> Changes { get; set; } = [];
    public List<DayResult> Days { get; set; } = [];

    public string StageName => new[] { "Ларёк", "Магазин", "Торговая сеть" }[Stage];
    public decimal Revenue => Ledger.Where(x => x.Type == "Продажа" && x.Detail != ManualSaleDetail).Sum(x => x.Amount);
    public int RequiredProducts => Stage == 0 ? 4 : Catalog.Length;
    public int UpgradeCost => Stage == 0 ? 14000 : 56000;
    public int NewShopStockReserve => Stage == 1 ? Catalog.Sum(product => product.Cost * NewShopStarterStock) : 0;
    public int ExpansionCashRequired => UpgradeCost + NewShopStockReserve;
    public decimal ExpansionCashShortfall => Math.Max(0, ExpansionCashRequired - Cash);
    public bool CanUpgrade => Stage < 2 && OpenProducts >= RequiredProducts && ExpansionCashShortfall == 0;
    public int SalesBoostPrice => 450 + SalesBoost * 250;
    public int SupplyBoostPrice => 350 + SupplyBoost * 200;
    public int AdvertisingPrice => 550 + AdvertisingLevel * 275;
    public bool AutoSupplyUnlocked => AutoSupplyAccess ?? Shops.Any(shop => shop.Rules.Count > 0);
    public int AdvertisingBuyers => Math.Min(AdvertisingLevel, 3)
        + Math.Clamp(AdvertisingLevel - 3, 0, 4) * 2
        + Math.Max(AdvertisingLevel - 7, 0) * 3;
    public decimal LastShiftRevenue => Ledger.Where(entry => entry.Day == Day - 1
        && entry.Type == "Продажа" && entry.Detail != ManualSaleDetail).Sum(entry => entry.Amount);
    public decimal OwnerWithdrawn => -Ledger.Where(entry => entry.Type == "Вывод").Sum(entry => entry.Amount);
    public decimal AvailableWithdrawal => Math.Max(0m, Cash - OpeningCash);
    public int NextAdvertisingBonus => AdvertisingLevel < 3 ? 1 : AdvertisingLevel < 7 ? 2 : 3;

    public bool IsOpen(Product product) => product.Id < OpenProducts;
    public IEnumerable<Product> MissingProducts(Shop shop) =>
        Catalog.Take(OpenProducts).Where(product => shop.Stock[product.Id] == 0);
    public int UnlockPrice(Product product) => UnlockPrices[product.Id];
    public bool MayUnlock(Product product) => product.Id == OpenProducts && (Stage > 0 || OpenProducts < 4);
    public decimal ClientSalePrice(Product product) => product.Price * (100 + SalesBoost * BoostStep) / 100m;
    public decimal AutoSupplyPrice(Product product) => product.Cost * (100 - SupplyBoost * BoostStep) / 100m;

    private static Shop NewShop(int id, string name) =>
        new(id, name, new int[Catalog.Length], Catalog.Select(_ => InitialWeight).ToArray(), []);

    public static Game Create()
    {
        var game = new Game { OpenProducts = InitialProducts, AutoSupplyAccess = false };
        foreach (var product in Catalog.Take(game.OpenProducts))
            game.Buy(game.Shops[0], product, NewShopStarterStock, "Стартовая поставка");
        return game;
    }

    private void Record(Shop shop, string type, Product? product, int units, decimal amount, string detail)
    {
        Cash += amount;
        Ledger.Add(new(Ledger.Count + 1, Day, shop.Id, type, product?.Id, units, amount, Cash,
            product is null ? null : shop.Stock[product.Id], detail));
    }

    public void Buy(Shop shop, Product product, int quantity, string detail = "Ручной заказ") =>
        BuyAtPrice(shop, product, quantity, product.Cost, detail);

    private void BuyAtPrice(Shop shop, Product product, int quantity, decimal unitPrice, string detail)
    {
        RequireProduct(product);
        if (quantity is < 1 or > 10000)
            throw new GameRuleException("Количество должно быть от 1 до 10 000.");
        decimal total = unitPrice * quantity;
        if (Cash < total)
            throw new GameRuleException($"Для поставки нужно {total:0.##} ₽. В кассе {Cash:0.##} ₽.");
        shop.Stock[product.Id] += quantity;
        Record(shop, "Поставка", product, quantity, -total, detail);
        RefreshShortageLocks();
    }

    public void Sell(Shop shop, Product product, int quantity) =>
        SellAtPrice(shop, product, quantity, product.ManualSalePrice, ManualSaleDetail);

    private void SellAtPrice(Shop shop, Product product, int quantity, decimal unitPrice, string detail)
    {
        RequireProduct(product);
        if (quantity is < 1 or > 10000)
            throw new GameRuleException("Количество должно быть от 1 до 10 000.");
        if (shop.Stock[product.Id] < quantity)
            throw new GameRuleException($"В этой точке осталось {shop.Stock[product.Id]} шт. товара «{product.Name}».");
        shop.Stock[product.Id] -= quantity;
        Record(shop, "Продажа", product, quantity, unitPrice * quantity, detail);
        if (shop.Stock[product.Id] == 0)
            RefreshShortageLocks();
    }

    public void Withdraw(Shop shop, decimal amount)
    {
        if (amount <= 0 || amount != decimal.Round(amount, 2))
            throw new GameRuleException("Введи положительную сумму с точностью до копейки.");
        if (amount > AvailableWithdrawal)
            throw new GameRuleException("Выплата ограничена заработанными деньгами сверх стартовой кассы.");

        Record(shop, "Вывод", null, 0, -amount, "Выплата владельцу из общей кассы");
    }

    private void RequireProduct(Product product)
    {
        if (!IsOpen(product))
            throw new GameRuleException($"Сначала открой товар «{product.Name}».");
    }

    public void Unlock(Shop shop, Product product)
    {
        if (!MayUnlock(product))
            throw new GameRuleException("Открывай товары по порядку. Фрукты доступны после открытия магазина.");
        int cost = UnlockPrice(product);
        if (Cash < cost)
            throw new GameRuleException($"Для открытия товара нужно {cost:N0} ₽ из общей кассы.");

        OpenProducts++;
        shop.Stock[product.Id] += UnlockStock;
        Record(shop, "Открытие товара", product, UnlockStock, -cost, "Открыт новый товар. Первые 4 шт. включены.");
        RefreshShortageLocks();
    }

    public void BuyBoost(Shop shop, BoostKind kind)
    {
        var (level, price, name) = kind switch
        {
            BoostKind.Sales => (SalesBoost, SalesBoostPrice, "Доход от клиентов"),
            BoostKind.Supply => (SupplyBoost, SupplyBoostPrice, "Скидка на автопоставку"),
            BoostKind.Advertising => (AdvertisingLevel, AdvertisingPrice, "Реклама"),
            _ => throw new GameRuleException("Неизвестное улучшение.")
        };
        if (level >= MaxBoostLevel)
            throw new GameRuleException("Уже достигнут максимальный уровень.");
        if (Cash < price)
            throw new GameRuleException($"Для прокачки нужно {price:N0} ₽ из общей кассы.");

        switch (kind)
        {
            case BoostKind.Sales: SalesBoost++; break;
            case BoostKind.Supply: SupplyBoost++; break;
            case BoostKind.Advertising: AdvertisingLevel++; break;
        }
        Record(shop, "Прокачка", null, 0, -price, $"{name} · уровень {level + 1}");
    }

    public void UnlockAutoSupply(Shop shop)
    {
        if (AutoSupplyUnlocked)
            throw new GameRuleException("Автопоставка уже открыта.");
        if (Cash < AutoSupplyUnlockPrice)
            throw new GameRuleException("Для открытия автопоставки нужно 8 000 ₽ из общей кассы.");

        AutoSupplyAccess = true;
        Record(shop, "Открытие автопоставки", null, 0, -AutoSupplyUnlockPrice, "Доступ ко всем торговым точкам");
    }

    public void Upgrade(Shop shop)
    {
        if (!CanUpgrade)
            throw new GameRuleException("Сначала выполни условия следующего этапа.");
        Record(shop, "Расширение", null, 0, -UpgradeCost, Stage == 0 ? "Ларёк стал магазином" : "Открыта вторая точка");
        Stage++;
        if (Stage == 2)
        {
            Shops.Add(NewShop(2, "У вокзала"));
            RefreshShortageLocks();
        }
    }

    public void SetRule(Shop shop, Product product, bool enabled, int threshold, int quantity)
    {
        if (!AutoSupplyUnlocked)
            throw new GameRuleException("Сначала открой автопоставку за 8 000 ₽.");
        RequireProduct(product);
        if (enabled && (threshold is < 0 or > 1000 || quantity is < 1 or > 1000))
            throw new GameRuleException("Порог от 0 до 1 000, размер партии от 1 до 1 000.");
        shop.Rules.RemoveAll(rule => rule.Product == product.Id);
        if (enabled)
            shop.Rules.Add(new(product.Id, threshold, quantity));
    }

    public int Simulate(int days)
    {
        if (days is < 1 or > 30)
            throw new GameRuleException("Выбери от 1 до 30 игровых дней.");
        RequireStock();
        return AdvanceDays(days);
    }

    public void StartIdle(DateTimeOffset now)
    {
        RequireStock();
        NextDayAt ??= now.AddSeconds(SecondsPerDay);
    }

    public void PauseIdle()
    {
        NextDayAt = null;
    }

    public void EnableStarterRules(Shop shop)
    {
        foreach (var product in Catalog.Take(OpenProducts))
        {
            if (!shop.Rules.Exists(rule => rule.Product == product.Id))
                SetRule(shop, product, true, threshold: StarterThreshold, quantity: 8);
        }
    }

    public IdleResult? AdvanceIdle(DateTimeOffset now)
    {
        if (NextDayAt is not DateTimeOffset due || now < due)
            return null;

        long dueDays = (now - due).Ticks / TimeSpan.FromSeconds(SecondsPerDay).Ticks + 1;
        int playedDays = (int)Math.Min(dueDays, MaxIdleDays);
        int startOfLedger = Ledger.Count;
        int startOfDays = Days.Count;
        int completed = AdvanceDays(playedDays);
        if (ShortageLocks.Count == 0)
            NextDayAt = due.AddSeconds(dueDays * SecondsPerDay);
        return new(completed,
            Ledger.Skip(startOfLedger).Where(entry => entry.Type == "Продажа").Sum(entry => entry.Amount),
            -Ledger.Skip(startOfLedger).Where(entry => entry.Type == "Поставка").Sum(entry => entry.Amount),
            Days.Skip(startOfDays).Sum(day => day.Served),
            ShortageLocks.Count == 0 ? dueDays - playedDays : 0);
    }

    public bool RefreshShortageLocks()
    {
        bool changed = false;
        bool wasBlocked = ShortageLocks.Count > 0;
        foreach (var shop in Shops)
        {
            if (MissingProducts(shop).Any())
                changed |= ShortageLocks.Add(shop.Id);
            else
                changed |= ShortageLocks.Remove(shop.Id);
        }
        if (!wasBlocked && ShortageLocks.Count > 0)
            ShortageIncident = Guid.NewGuid();
        if (ShortageLocks.Count > 0 && NextDayAt is not null)
        {
            PauseIdle();
            changed = true;
        }
        return changed;
    }

    private void RequireStock()
    {
        RefreshShortageLocks();
        if (ShortageLocks.Count > 0)
            throw new GameRuleException("Смена закрыта. Пополни все отсутствующие товары, указанные на «Улице».");
    }

    // Run the same deterministic shift on isolated inventory, without copying historical entries.
    public int[] PreviewPurchases(int shopId)
    {
        if (NextDayAt is null || ShortageLocks.Count != 0) return [];
        var preview = (Game)MemberwiseClone();
        preview.Shops = Shops.Select(shop => shop with
        {
            Stock = [.. shop.Stock], Weights = [.. shop.Weights], Rules = [.. shop.Rules]
        }).ToList();
        preview.ShortageLocks = [];
        preview.Ledger = [];
        preview.Changes = [];
        preview.Days = [];
        preview.AdvanceDays(1);
        return preview.Ledger.Where(row => row.Shop == shopId && row.Type == "Продажа")
            .Select(row => row.Product!.Value).ToArray();
    }

    private int AdvanceDays(int days)
    {
        int completed = 0;
        while (completed < days && ShortageLocks.Count == 0)
        {
            for (int index = 0; index < Shops.Count; index++)
            {
                int adBuyers = AdvertisingBuyers / Shops.Count
                    + (index < AdvertisingBuyers % Shops.Count ? 1 : 0);
                SimulateShop(Shops[index], adBuyers);
                if (ShortageLocks.Count > 0)
                    break;
            }
            Day++;
            completed++;
        }
        return completed;
    }

    private void SimulateShop(Shop shop, int adBuyers)
    {
        var rules = AutoSupplyUnlocked ? shop.Rules.OrderBy(x => x.Product) : Enumerable.Empty<SupplyRule>();
        foreach (var rule in rules)
        {
            var product = Catalog[rule.Product];
            if (!IsOpen(product) || shop.Stock[product.Id] > rule.Threshold)
                continue;

            string reason = $"Автозаказ · остаток {shop.Stock[product.Id]} ≤ {rule.Threshold}";
            decimal unitPrice = AutoSupplyPrice(product);
            if (Cash >= unitPrice * rule.Quantity)
                BuyAtPrice(shop, product, rule.Quantity, unitPrice, reason);
            else
                Record(shop, "Пропуск автозаказа", product, 0, 0,
                    $"{reason}. На {rule.Quantity} шт. нужно {unitPrice * rule.Quantity:0.##} ₽, в кассе {Cash:0.##} ₽.");
        }

        int buyers = 0;
        int served = 0;
        int missing = 0;
        foreach (var product in Catalog.Take(OpenProducts))
        {
            int id = product.Id;
            int baseDemand = product.Demand + Stage + (Day + id + shop.Id) % 3 - 1;
            int organic = (baseDemand * shop.Weights[id] + 50) / 100;
            int position = (id - (Day - 1) % OpenProducts + OpenProducts) % OpenProducts;
            int extra = adBuyers / OpenProducts + (position < adBuyers % OpenProducts ? 1 : 0);
            int requested = organic + extra;
            int sold = 0;
            // Каждый покупатель просит одну единицу выбранного товара.
            for (int customer = 0; customer < requested && shop.Stock[id] > 0 && ShortageLocks.Count == 0; customer++)
            {
                SellAtPrice(shop, product, 1, ClientSalePrice(product), $"Покупатель № {buyers + customer + 1}");
                sold++;
            }
            buyers += requested;
            served += sold;
            missing += requested - sold;
            UpdateDemand(shop, product, organic, Math.Min(organic, sold));
            if (ShortageLocks.Count > 0)
                break;
        }
        Days.Add(new(Day, shop.Id, buyers, served, missing));
    }

    private void UpdateDemand(Shop shop, Product product, int requested, int sold)
    {
        // При дефиците продажи занижают спрос, поэтому пропускаем такой день.
        if (requested != sold)
            return;

        int previous = shop.Weights[product.Id];
        int target = 100 + (sold - product.Demand - Stage) * 10;
        int next = Math.Clamp((previous * 3 + target + 2) / 4, 75, 140);
        shop.Weights[product.Id] = next;
        if (next != previous)
            Changes.Add(new(Day, shop.Id, product.Id, previous, next, requested, sold));
    }

    public void ResetAdaptation()
    {
        foreach (var shop in Shops)
            Array.Fill(shop.Weights, InitialWeight);
        AdaptationStarted = Day;
    }
}

public sealed class GameRuleException(string message) : Exception(message);

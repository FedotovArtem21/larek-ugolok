namespace Larek;

public static class Verification
{
    public static void Run()
    {
        VerifyCampaignArt();
        VerifySeparatePlayers();
        VerifyPurchasePreview();
        var game = Game.Create();
        var shop = game.Shops[0];
        var coffee = Game.Catalog[0];
        int stock = shop.Stock[0];
        decimal cash = game.Cash;
        decimal afterTrade = cash - 3 * coffee.Cost + 72m;
        game.Buy(shop, coffee, 3);
        game.Sell(shop, coffee, 2);
        Check(shop.Stock[0] == stock + 1 && game.Cash == afterTrade, "Поставка и продажа");
        var lemonade = Game.Catalog[1];
        game.Sell(shop, lemonade, 3);
        afterTrade += 86.40m;
        Check(game.Cash == afterTrade && game.Revenue == 0, "Ручная продажа по 40% закупки с копейками без зачёта в расширение");

        Reject(() => game.Sell(shop, coffee, 1000));
        Reject(() => game.Buy(shop, coffee, 10000));
        Check(shop.Stock[0] == stock + 1 && game.Cash == afterTrade, "Отклонение без изменения данных");

        VerifyAutoSupplyAccess();
        game.AutoSupplyAccess = true;
        game.SetRule(shop, coffee, true, 12, 8);
        game.Simulate(1);
        Check(game.Ledger.Any(x => x.Detail.StartsWith("Автозаказ") && x.Amount == -8 * coffee.Cost), "Автозаказ");
        Check(game.Changes.Count > 0, "Изменение весов");
        var ledgerSnapshot = game.Ledger.ToArray();
        game.ResetAdaptation();
        Check(shop.Weights.All(x => x == 100) && game.Ledger.SequenceEqual(ledgerSnapshot), "Сброс весов и неизменность операций");

        game = VerifyCampaign();
        var second = game.Shops[1];
        game.SetRule(second, coffee, false, 0, 0);
        game.Sell(second, coffee, second.Stock[0]);
        Check(second.Stock[0] == 0 && game.Ledger.Last().Shop == second.Id, "Запасы и история второй точки");

        decimal balance = Game.OpeningCash;
        foreach (var operation in game.Ledger)
        {
            balance += operation.Amount;
            Check(balance == operation.CashAfter, $"Сверка кассы в операции {operation.Id}");
        }
        Check(balance == game.Cash, "Сверка итоговой кассы");

        foreach (var location in game.Shops)
        foreach (var product in Game.Catalog)
        {
            var entries = game.Ledger.Where(x => x.Shop == location.Id && x.Product == product.Id);
            int balanceUnits = 0;
            foreach (var entry in entries)
            {
                balanceUnits += entry.Type == "Продажа" ? -entry.Units : entry.Units;
                Check(balanceUnits == entry.StockAfter, $"Сверка остатка в операции {entry.Id}");
            }
            Check(balanceUnits == location.Stock[product.Id], "Сверка остатка");
        }

        // Refill manually after the last sale, then verify automatic orders before another stockout.
        foreach (var location in game.Shops)
            foreach (var product in Game.Catalog)
                if (location.Stock[product.Id] < 15)
                    game.Buy(location, product, 15 - location.Stock[product.Id]);
        game.SetRule(second, coffee, true, 15, 2);
        game.Simulate(1);
        var automaticOrder = game.Ledger.Last(x => x.Shop == second.Id && x.Product == coffee.Id && x.Type == "Поставка");
        decimal balanceBeforeOrder = game.Ledger[automaticOrder.Id - 2].CashAfter;
        Check(automaticOrder.Amount == -2 * coffee.Cost && automaticOrder.CashAfter == balanceBeforeOrder - 2 * coffee.Cost,
            $"Автозаказ второй точки оплачивается из общей кассы. Операция: {automaticOrder}, касса перед ней: {balanceBeforeOrder}");

        game.SetRule(second, coffee, true, 15, 1000);
        game.Simulate(1);
        Check(game.Ledger.Any(x => x.Shop == second.Id && x.Type == "Пропуск автозаказа"
            && x.StockAfter > 0 && x.Amount == 0), "Недостаток денег для автозаказа");
        VerifyIdle();
        VerifyShortage();
        VerifySingleStockout();
        VerifyBoosts();
        VerifyAdvertising();
        VerifyWithdrawal();
        VerifySaveAndReset();
        Console.WriteLine($"Проверки пройдены. Операций: {game.Ledger.Count}, касса: {game.Cash} ₽.");
    }

    private static Game VerifyCampaign()
    {
        var game = Game.Create();
        var first = game.Shops[0];
        var start = DateTimeOffset.UnixEpoch;
        game.StartIdle(start);
        int storeAt = 0;
        int networkAt = 0;

        for (int shift = 1; shift <= 70; shift++)
        {
            while (game.OpenProducts < Game.Catalog.Length)
            {
                var product = Game.Catalog[game.OpenProducts];
                if (!game.MayUnlock(product) || game.Cash < game.UnlockPrice(product) + 1500)
                    break;
                game.Unlock(first, product);
            }
            if (!game.AutoSupplyUnlocked && game.Cash >= 11000)
                game.UnlockAutoSupply(first);
            while (game.AdvertisingLevel < 3 && game.Cash >= game.AdvertisingPrice + 1500)
                game.BuyBoost(first, BoostKind.Advertising);
            if (game.AutoSupplyUnlocked)
                game.EnableStarterRules(first);
            else
                foreach (var product in Game.Catalog.Take(game.OpenProducts))
                    if (first.Stock[product.Id] <= Game.StarterThreshold && game.Cash >= product.Cost * 8)
                        game.Buy(first, product, 8);

            var now = start.AddSeconds(shift * Game.SecondsPerDay);
            Check(game.AdvanceIdle(now) is { Days: 1 }, $"Смена кампании {shift}");
            if (networkAt > 0)
                break;
            // Reserve enough for the next restock at both locations.
            if (!game.CanUpgrade || (game.Stage == 1 && game.Cash < game.ExpansionCashRequired + game.NewShopStockReserve))
                continue;

            decimal cashBefore = game.Cash;
            int cost = game.UpgradeCost;
            game.Upgrade(first);
            Check(game.Cash == cashBefore - cost, "Расширение оплачено из общей кассы");
            if (game.Stage == 1)
            {
                storeAt = shift;
                continue;
            }

            networkAt = shift;
            var second = game.Shops[1];
            Check(game.ShortageLocks.Contains(second.Id), "Новую пустую точку нужно заполнить");
            foreach (var product in Game.Catalog)
                game.Buy(second, product, Game.NewShopStarterStock);
            game.EnableStarterRules(second);
            game.StartIdle(now);
        }

        Check(storeAt == 18 && networkAt == 42, $"Темп контрольной кампании. Магазин после смены {storeAt}, сеть после смены {networkAt}");
        Check(game.Days.Any(day => day.Shop == 2 && day.Day == networkAt + 1 && day.Served > 0),
            "Вторая точка обслуживает покупателей после открытия сети");
        Check(game.LastShiftRevenue > 0 && game.LastShiftRevenue == game.Ledger
            .Where(entry => entry.Day == networkAt + 1 && entry.Detail.StartsWith("Покупатель")).Sum(entry => entry.Amount),
            "В конце смены показана фактическая выручка обеих точек");
        Console.WriteLine($"Кампания: магазин после {storeAt}-й смены, сеть после {networkAt}-й смены.");
        return game;
    }

    private static void VerifyShortage()
    {
        var firstDay = Game.Create();
        firstDay.Simulate(1);
        Check(firstDay.Revenue == 1116 && firstDay.Days[0].Served == 6,
            "Первый день использует только стартовые товары");

        var game = new Game();
        var shop = game.Shops[0];
        foreach (var product in Game.Catalog)
            game.Buy(shop, product, 8);
        var start = DateTimeOffset.UnixEpoch;
        foreach (var product in Game.Catalog.Take(3))
            game.Sell(shop, product, shop.Stock[product.Id] - 1);
        game.StartIdle(start);
        var report = game.AdvanceIdle(start.AddMinutes(2));
        Check(report is { Days: 1 } && game.ShortageLocks.Contains(shop.Id) && game.NextDayAt is null,
            "Первый закончившийся товар закрывает смену и останавливает расчёт следующих смен");
        Check(game.Ledger.Last().Product == 0 && report?.Customers == 1, "После закрытия следующих продаж нет");
        Reject(() => game.StartIdle(start));
        Reject(() => game.Simulate(7));
        decimal cashBeforeSale = game.Cash;
        var cookie = Game.Catalog[3];
        game.Sell(shop, cookie, 1);
        Check(game.Cash == cashBeforeSale + cookie.ManualSalePrice && game.NextDayAt is null,
            "Ручная продажа доступна после закрытия смены");
        game.Sell(shop, Game.Catalog[1], 1);
        game.Sell(shop, Game.Catalog[2], 1);
        game.Buy(shop, Game.Catalog[0], 1);
        Check(shop.Stock.Count(count => count == 0) == 2 && game.ShortageLocks.Contains(shop.Id),
            "Смену нельзя открыть после неполного пополнения");
        Reject(() => game.StartIdle(start));
        game.Buy(shop, Game.Catalog[1], 1);
        game.Buy(shop, Game.Catalog[2], 1);
        Check(game.ShortageLocks.Count == 0 && game.NextDayAt is null, "Полное пополнение снимает блокировку");
        game.StartIdle(start);
        Check(game.NextDayAt is not null, "После пополнения смену можно открыть");
    }

    private static void VerifySingleStockout()
    {
        foreach (var (stage, id) in new[] { (0, 1), (1, 1), (2, 1), (2, 2) })
        {
            var game = new Game { Stage = stage, OpenProducts = 2 + stage * 2, Cash = 100000 };
            if (stage == 2)
                game.Shops.Add(new Shop(2, "У вокзала", new int[6], Enumerable.Repeat(100, 6).ToArray(), []));
            foreach (var location in game.Shops)
                foreach (var item in Game.Catalog.Take(game.OpenProducts))
                    game.Buy(location, item, 20);

            var shop = game.Shops.Single(location => location.Id == id);
            var coffee = Game.Catalog[0];
            var now = DateTimeOffset.UnixEpoch;
            game.StartIdle(now);
            game.Sell(shop, coffee, 20);
            Check(game.ShortageLocks.SetEquals([id]) && game.NextDayAt is null, "Ручная продажа последней единицы");
            Reject(() => game.StartIdle(now));
            game.Buy(shop, coffee, 1);
            game.StartIdle(now);
            var result = game.AdvanceIdle(now.AddMinutes(10));
            Check(result?.Days == 1 && game.NextDayAt is null && game.ShortageLocks.SetEquals([id]),
                $"Первая пустая позиция останавливает все точки, этап {stage}, точка {id}");
            Check(game.Ledger.Last().Shop == id && game.Ledger.Last().Product == 0, "После дефицита продаж нет");
            if (stage == 2 && id == 1)
                Check(game.Shops[1].Stock[0] == 20, "Вторая точка не продолжает закрытую смену");
        }
    }

    private static void VerifyIdle()
    {
        var game = Game.Create();
        game.AutoSupplyAccess = true;
        var start = DateTimeOffset.UnixEpoch;
        var shop = game.Shops[0];
        game.SetRule(shop, Game.Catalog[0], true, 5, 10);
        game.EnableStarterRules(shop);
        Check(shop.Rules.Count == 2 && shop.Rules.Single(x => x.Product == 0).Quantity == 10,
            "Стартовые автопоставки сохраняют существующие правила");
        Check(game.AdvanceIdle(start.AddHours(1)) is null, "На паузе смены не идут");
        game.StartIdle(start);
        Check(game.AdvanceIdle(start.AddSeconds(14)) is null, "Неполная смена не начисляется");
        decimal startCash = game.Cash;
        var instant = start.AddSeconds(46);
        var update = game.AdvanceIdle(instant);
        Check(update is { Days: 3, Customers: > 0 } && game.Day == 4, "Три смены начислены без ручных действий");
        Check(update is not null && startCash + update.Revenue - update.SupplyCost == game.Cash,
            "Доход и поставки трех смен сходятся с кассой");
        Check(game.NextDayAt == start.AddSeconds(60) && game.AdvanceIdle(instant) is null,
            "Повторный запрос не начисляет уже учтенные смены");

        var afterAbsence = instant.AddHours(1);
        update = game.AdvanceIdle(afterAbsence);
        Check(update is { Days: Game.MaxIdleDays, SkippedDays: > 0 }
            && game.AdvanceIdle(afterAbsence) is null, "Лимит офлайн-смен действует и при повторном запросе");
        game.PauseIdle();
        Check(game.AdvanceIdle(afterAbsence.AddMinutes(1)) is null, "Пауза останавливает таймер");
        game.StartIdle(afterAbsence);
        Check(game.AdvanceIdle(afterAbsence) is null, "После возобновления начинается новая смена");
    }

    private static void VerifyBoosts()
    {
        var expansion = new Game { Cash = 100000, OpenProducts = 2 };
        Check(!expansion.CanUpgrade, "Одной кассы недостаточно для расширения");
        expansion.OpenProducts = 4;
        Check(expansion.CanUpgrade, "При четырёх товарах можно построить магазин");
        expansion.Upgrade(expansion.Shops[0]);
        Check(!expansion.CanUpgrade, "Для сети нужен весь ассортимент");
        var margins = Game.Catalog.Select(product => product.Price - product.Cost).ToArray();
        Check(margins.Zip(margins.Skip(1)).All(pair => pair.First < pair.Second), "Маржа растёт с каждым открытым товаром");

        var game = Game.Create();
        game.AutoSupplyAccess = true;
        var shop = game.Shops[0];
        var coffee = Game.Catalog[0];
        var croissant = Game.Catalog[2];
        Reject(() => game.Buy(shop, croissant, 1));
        Reject(() => game.Unlock(shop, Game.Catalog[3]));
        Check(game.OpenProducts == 2 && !game.CanUpgrade, "Старт с двумя товарами");
        decimal cash = game.Cash;
        game.Unlock(shop, croissant);
        Check(game.Cash == cash - game.UnlockPrice(croissant) && shop.Stock[2] == 4, "Открытие товара из общей кассы");
        Reject(() => game.Upgrade(shop));
        game.BuyBoost(shop, BoostKind.Sales);
        game.BuyBoost(shop, BoostKind.Supply);
        Check(game.ClientSalePrice(coffee) == 194.67m && game.AutoSupplyPrice(coffee) == 87.30m,
            "Каждый уровень даёт 3% от базовой цены");
        decimal before = game.Cash;
        game.Sell(shop, coffee, 1);
        Check(game.Cash == before + 36m, "Прокачка не изменяет цену ручной продажи");
        game.SetRule(shop, coffee, true, 10, 2);
        game.Simulate(1);
        Check(game.Ledger.Any(entry => entry.Detail.StartsWith("Автозаказ") && entry.Amount == -174.60m),
            "Фактическое списание автопоставки со скидкой");
        Check(game.Ledger.Any(entry => entry.Detail.StartsWith("Покупатель") && entry.Amount == 194.67m),
            "Повышенная цена применяется в автоматической продаже");
        game.Cash = 100000;
        for (int level = 1; level < Game.MaxBoostLevel; level++)
        {
            game.BuyBoost(shop, BoostKind.Sales);
            game.BuyBoost(shop, BoostKind.Supply);
        }
        Reject(() => game.BuyBoost(shop, BoostKind.Sales));
        Reject(() => game.BuyBoost(shop, BoostKind.Supply));
        Check(game.ClientSalePrice(coffee) == 245.70m && game.AutoSupplyPrice(coffee) == 63m, "Предел 30%");
    }

    private static void VerifyAutoSupplyAccess()
    {
        var game = Game.Create();
        var shop = game.Shops[0];
        Check(!game.AutoSupplyUnlocked, "При старте автопоставка закрыта");
        Reject(() => game.EnableStarterRules(shop));
        Reject(() => game.UnlockAutoSupply(shop));
        game.Cash = 8000;
        game.UnlockAutoSupply(shop);
        Check(game.AutoSupplyUnlocked && game.Cash == 0 && game.Ledger.Last().Amount == -8000,
            "Автопоставка открывается за 8 000 ₽");
        game.EnableStarterRules(shop);
        Check(shop.Rules.Count == 2, "Автопоставка работает только с открытыми позициями");
        Reject(() => game.UnlockAutoSupply(shop));
    }

    private static void VerifyAdvertising()
    {
        var game = Game.Create();
        var shop = game.Shops[0];
        var expected = new[] { 1, 2, 3, 5, 7, 9, 11, 14, 17, 20 };
        game.Cash = 100000;
        foreach (var buyers in expected)
        {
            int price = game.AdvertisingPrice;
            game.BuyBoost(shop, BoostKind.Advertising);
            Check(game.AdvertisingBuyers == buyers && game.Ledger.Last().Amount == -price,
                "Реклама списывает верную сумму и добавляет покупателей");
        }
        Reject(() => game.BuyBoost(shop, BoostKind.Advertising));
        foreach (var product in Game.Catalog.Take(2))
            game.Buy(shop, product, 20);
        game.Simulate(1);
        Check(game.Days[0].Served == 26, "На 10-м уровне обслужено 6 обычных и 20 рекламных покупателей");

        var network = new Game { Stage = 2, AdvertisingLevel = 4, Cash = 100000 };
        network.Shops.Add(new Shop(2, "Вторая точка", new int[6], Enumerable.Repeat(100, 6).ToArray(), []));
        foreach (var location in network.Shops)
            foreach (var product in Game.Catalog)
                network.Buy(location, product, 20);
        network.Simulate(1);
        Check(network.Days.Sum(day => day.Served) == 59, "Пять рекламных покупателей распределены по двум точкам");
    }

    private static void VerifyWithdrawal()
    {
        var game = Game.Create();
        var shop = game.Shops[0];
        Reject(() => game.Withdraw(shop, 1m));
        game.Simulate(2);
        decimal cash = game.Cash;
        decimal earned = game.AvailableWithdrawal;
        Check(earned > 0, "После продаж заработано достаточно для выплаты");
        Reject(() => game.Withdraw(shop, earned + 0.01m));
        Reject(() => game.Withdraw(shop, 1.001m));
        game.Withdraw(shop, 100.25m);
        Check(game.Cash == cash - 100.25m && game.OwnerWithdrawn == 100.25m && game.AvailableWithdrawal == earned - 100.25m,
            "Выплата отдельно учитывается в журнале и уменьшает доступный остаток");
        Check(game.Ledger.Last() is { Type: "Вывод", Amount: -100.25m }, "Выплата записывается отдельной операцией");
    }

    private static void VerifySaveAndReset()
    {
        var folder = Directory.CreateTempSubdirectory("larek-settings-");
        var savePath = Path.Combine(folder.FullName, "game.json");
        try
        {
            var store = new GameStore(savePath);
            store.Change((game, _) =>
            {
                game.Unlock(game.Shops[0], Game.Catalog[2]);
                game.Simulate(1);
            });
            var (manualSave, _) = store.Change(static (_, _) => { });
            var reopened = new GameStore(savePath).Read(out _);
            Check(reopened.Cash == manualSave.Cash && reopened.Day == 2 && reopened.OpenProducts == 3,
                "Ручное сохранение доступно после перезапуска");

            store.ResetProgress();
            var reset = new GameStore(savePath).Read(out _);
            var initial = Game.Create();
            Check(reset.Stage == 0 && reset.Day == 1 && reset.Cash == initial.Cash
                && reset.OpenProducts == initial.OpenProducts && reset.NextDayAt is null
                && reset.Ledger.SequenceEqual(initial.Ledger) && reset.Shops.Count == 1,
                "Сброс заменяет сохранение новой игрой");
        }
        finally
        {
            File.Delete(savePath);
            File.Delete(savePath + ".tmp");
            folder.Delete();
        }
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (GameRuleException) { return; }
        throw new InvalidOperationException("Ожидался отказ операции.");
    }

    private static void Check(bool success, string name)
    {
        if (!success)
            throw new InvalidOperationException($"Проверка не пройдена: {name}");
    }

    private static void VerifyCampaignArt()
    {
        var scenes = new[] { Campaign.For(0, 1), Campaign.For(1, 1), Campaign.For(2, 2) };
        Check(scenes.All(scene => scene.Count == Game.MaxBoostLevel), "Объект на каждом уровне рекламы");
        var names = scenes.SelectMany(scene => scene).Select(ad => ad.Name);
        Check(names.Distinct().Count() == 3 * Game.MaxBoostLevel, "Разные рекламные объекты");
        Check(Campaign.For(2, 1).SequenceEqual(scenes[1]), "Магазин сохраняет оформление в сети");
    }

    private static void VerifyPurchasePreview()
    {
        var game = Game.Create();
        var shop = game.Shops[0];
        Check(game.PreviewPurchases(shop.Id).Length == 0, "Нет выдачи во время паузы");
        game.Sell(shop, Game.Catalog[0], shop.Stock[0] - 1);
        game.StartIdle(DateTimeOffset.UtcNow);
        int before = game.Ledger.Count;
        var snapshot = System.Text.Json.JsonSerializer.Serialize(game);
        var items = game.PreviewPurchases(shop.Id);
        Check(items.SequenceEqual(new[] { 0 }), "После последней чашки выдача прекращается");
        Check(snapshot == System.Text.Json.JsonSerializer.Serialize(game), "Прогноз не меняет игру");
        game.Simulate(1);
        Check(game.Ledger.Skip(before).Select(entry => entry.Product!.Value).SequenceEqual(items),
            "Прогноз совпадает с покупками");
    }
    private static void VerifySeparatePlayers()
    {
        var folder = Directory.CreateTempSubdirectory("larek-players-");
        try
        {
            string NewPlayer() => PlayerSavePath.Resolve(new Microsoft.AspNetCore.Http.DefaultHttpContext(), folder.FullName);
            string firstPath = NewPlayer();
            string secondPath = NewPlayer();
            Check(firstPath != secondPath, "Separate browser identities");
            var returning = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            returning.Request.Headers.Cookie = "larek.player=" + Path.GetFileNameWithoutExtension(firstPath);
            Check(PlayerSavePath.Resolve(returning, folder.FullName) == firstPath, "Returning browser preserves identity");
            var first = new GameStore(firstPath);
            var second = new GameStore(secondPath);
            var (changed, _) = first.Change((game, _) => game.Buy(game.Shops[0], Game.Catalog[0], 1));
            decimal initialCash = second.Read(out _).Cash;
            Check(initialCash == Game.Create().Cash && initialCash != changed.Cash, "Purchases stay in one save");
            second.ResetProgress();
            Check(first.Read(out _).Cash == changed.Cash, "Reset stays in one save");
        }
        finally
        {
            foreach (FileInfo file in folder.GetFiles("*.json")) file.Delete();
            folder.Delete();
        }
    }
}

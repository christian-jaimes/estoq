using System.Diagnostics;
using System.Globalization;
using Estoq.Core.Products;

namespace Estoq.SpeedSeed;

internal sealed partial class Seeder
{
    private sealed class Line { public long ItemId; public int Variant; public int Qty; public long Price; public long Cost; public int Returned; }

    private sealed class SaleRef
    {
        public int SaleId; public int UserId; public int DiscountPct; public List<Line> Lines = []; public bool Voided; public string Status = "Completed";
    }

    private sealed record Evt(int Kind, SaleRef? Sale);

    private const int EvSale = 0, EvVoid = 1, EvReturn = 2, EvNoReceipt = 3;
    private const int Open = 9 * 3600, Close = 20 * 3600;

    private int _totalDays;
    private DateTime _dayStartUtc;
    private int[] _alive = [];
    private int _aliveCount;
    private double[] _weights = [];
    private double[] _cumWeight = [];
    private List<SaleRef>[] _futureReturns = [];
    private readonly List<Stmt> _statements = [];
    private Stmt _insProduct = null!, _insVariant = null!, _insRate = null!;
    private int _day;
    private double _ves = 20, _cop = 4300, _eur = 0.92;
    private int _adjustmentSec;

    private Stmt Track(Stmt s) { _statements.Add(s); s.Transaction(_tx); return s; }

    private void Prepare()
    {
        _insMovement = Track(Stmt.Insert(c, "stock_movements", "movement_id", "variant_id", "movement_type", "change_quantity", "after_quantity", "cost_price", "selling_price", "location_id", "sale_id", "return_id", "adjustment_id", "movement_description", "user_id", "created_at"));
        _insSale = Track(Stmt.Insert(c, "sales", "sale_id", "receipt_number", "sold_at", "user_id", "status", "currency_id", "discount_percent", "tax_percent", "tax_mode", "subtotal_amount", "discount_amount", "tax_amount", "total_amount", "refunded_amount"));
        _insItem = Track(Stmt.Insert(c, "sale_items", "sale_item_id", "sale_id", "line_number", "variant_id", "quantity", "returned_quantity", "unit_price", "unit_cost"));
        _insPayment = Track(Stmt.Insert(c, "payments", "payment_id", "sale_id", "return_id", "payment_method_id", "currency_id", "amount", "exchange_rate", "base_amount", "direction"));
        _insReturn = Track(Stmt.Insert(c, "returns", "return_id", "return_number", "sale_id", "user_id", "return_type", "reason", "note", "refund_amount", "is_no_receipt", "created_at"));
        _insReturnItem = Track(Stmt.Insert(c, "return_items", "return_id", "variant_id", "sale_item_id", "return_quantity", "unit_price"));
        _insAdjustment = Track(Stmt.Insert(c, "stock_adjustments", "adjustment_id", "adjustment_type", "reason", "notes", "user_id", "created_at"));
        _insAudit = Track(Stmt.Insert(c, "audit_logs", "audit_log_id", "event_type", "entity_name", "entity_key", "field_name", "old_value", "new_value", "user_id", "approver_user_id", "created_at"));
        _insRate = Track(Stmt.Insert(c, "exchange_rates", "currency_id", "rate_to_base", "effective_at", "user_id", "created_at"));
        _insProduct = Track(Stmt.Insert(c, "products", "product_id", "product_name", "model_label", "product_type_id", "category_id", "brand_id", "description", "cost_price", "selling_price", "low_stock_threshold_quantity", "is_active", "created_at", "updated_at"));
        _insVariant = Track(Stmt.Insert(c, "product_variants", "variant_id", "product_id", "size_id", "color_id", "sku", "internal_barcode", "supplier_barcode", "cost_price", "selling_price", "on_hand_quantity", "needs_stock_correction", "is_active", "created_at", "updated_at"));
        _updItemReturned = Track(new Stmt(c, "UPDATE sale_items SET returned_quantity = returned_quantity + $0 WHERE sale_item_id = $1", 2));
        _updSaleReturn = Track(new Stmt(c, "UPDATE sales SET refunded_amount = refunded_amount + $0, subtotal_amount = subtotal_amount + $1, tax_amount = tax_amount + $2, total_amount = total_amount + $3, status = $4 WHERE sale_id = $5", 6));
        _updSaleVoid = Track(new Stmt(c, "UPDATE sales SET status = 'Voided', void_reason = $0, approver_user_id = $1, voided_at = $2 WHERE sale_id = $3", 4));
    }

    private void RollTransaction()
    {
        _tx!.Commit();
        _tx = c.BeginTransaction();
        foreach (var s in _statements)
        {
            s.Transaction(_tx);
        }
    }

    private DateTime At(int sec) => _dayStartUtc.AddSeconds(sec);

    private void Simulate(Stopwatch watch)
    {
        var today = DateTime.Now.Date;
        _totalDays = years * 365;
        _start = today.AddDays(-_totalDays);
        var specs = BuildSpecs(_totalDays);
        InsertCatalogue(specs);
        Console.WriteLine($"products {specs.Count}, variants {_variants}: {watch.Elapsed.TotalSeconds:F0}s");

        // Weights: growth over the years, busy Saturdays and a Nov-Dec season.
        _weights = new double[_totalDays];
        _cumWeight = new double[_totalDays];
        for (var d = 0; d < _totalDays; d++)
        {
            var date = _start.AddDays(d);
            var dow = date.DayOfWeek switch { DayOfWeek.Saturday => 1.6, DayOfWeek.Sunday => 0.55, DayOfWeek.Friday => 1.2, _ => 1.0 };
            var season = date.Month is 11 or 12 ? 1.45 : date.Month is 1 ? 0.8 : 1.0;
            _weights[d] = (0.55 + 0.95 * d / _totalDays) * dow * season * (0.85 + _rng.NextDouble() * 0.3);
        }

        var sum = _weights.Sum();
        var running = 0.0;
        var salesPerDay = new int[_totalDays];
        var assigned = 0;
        for (var d = 0; d < _totalDays; d++)
        {
            running += _weights[d];
            _cumWeight[d] = running / sum;
            var upTo = (int)Math.Round(_cumWeight[d] * saleTarget);
            salesPerDay[d] = upTo - assigned;
            assigned = upTo;
        }

        _futureReturns = new List<SaleRef>[_totalDays + 30];
        for (var i = 0; i < _futureReturns.Length; i++)
        {
            _futureReturns[i] = [];
        }

        var specIndex = 0;
        for (_day = 0; _day < _totalDays; _day++)
        {
            _dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(_start.AddDays(_day), TimeZoneInfo.Local);
            DailyRates();

            // New products arrive with their opening stock at 08:00.
            var openSec = 8 * 3600;
            while (specIndex < specs.Count && specs[specIndex].CreateDay <= _day)
            {
                foreach (var variantId in _specVariants[specIndex])
                {
                    _alive[_aliveCount++] = variantId;
                    Move(variantId, "add", _rng.Next(10, 61), 0, 0, null, null, null, "Opening stock", _ownerId, At(openSec++ % 3600 + 8 * 3600));
                }

                specIndex++;
            }

            var queue = new PriorityQueue<Evt, (int, long)>();
            long seq = 0;
            var times = new int[salesPerDay[_day]];
            for (var i = 0; i < times.Length; i++)
            {
                times[i] = Open + SaleSecond();
            }

            foreach (var t in times)
            {
                queue.Enqueue(new Evt(EvSale, null), (t, seq++));
            }

            foreach (var pending in _futureReturns[_day])
            {
                queue.Enqueue(new Evt(EvReturn, pending), (Open + 1800 + _rng.Next(Close - Open - 3600), seq++));
            }

            _futureReturns[_day] = [];
            var noReceipt = (int)(times.Length * 0.004 + _rng.NextDouble());
            for (var i = 0; i < noReceipt; i++)
            {
                queue.Enqueue(new Evt(EvNoReceipt, null), (Open + 1800 + _rng.Next(Close - Open - 3600), seq++));
            }

            while (queue.TryDequeue(out var evt, out var key))
            {
                switch (evt.Kind)
                {
                    case EvSale: DoSale(key.Item1, queue, ref seq); break;
                    case EvVoid: DoVoid(evt.Sale!, key.Item1); break;
                    case EvReturn: DoReturn(evt.Sale!, key.Item1); break;
                    default: DoNoReceiptReturn(key.Item1); break;
                }
            }

            EndOfDay();
            if (_day % 30 == 29)
            {
                RollTransaction();
            }

            if (_day % 120 == 119)
            {
                Console.WriteLine($"day {_day + 1}/{_totalDays}: sales {_saleId:N0}, movements {_movementCount:N0}, {watch.Elapsed.TotalMinutes:F1} min");
            }
        }
    }

    private int SaleSecond()
    {
        var span = Close - Open;
        var r = _rng.NextDouble();
        if (r < 0.3)
        {
            return _rng.Next(span);
        }

        var centre = r < 0.65 ? 4.0 / 11 : 9.0 / 11; // lunch and after-work peaks
        var v = (_rng.NextDouble() + _rng.NextDouble() + _rng.NextDouble() - 1.5) / 3 * 0.8 + centre;
        return Math.Clamp((int)(v * span), 0, span - 1);
    }

    private void DailyRates()
    {
        if (_day % 30 != 0)
        {
            return;
        }

        _ves *= 1 + 0.02 + _rng.NextDouble() * 0.12;
        _cop *= 0.98 + _rng.NextDouble() * 0.05;
        _eur *= 0.98 + _rng.NextDouble() * 0.04;
        var stamp = Db.Utc(At(8 * 3600));
        _insRate.Run(_vesCurrency, Math.Round(_ves, 2) > 0 ? (long)(_ves * 10_000) : 10_000, stamp, _ownerId, stamp);
        _insRate.Run(_copCurrency, (long)(_cop * 10_000), stamp, _ownerId, stamp);
        _insRate.Run(_eurCurrency, (long)(_eur * 10_000), stamp, _ownerId, stamp);
    }

    private List<int[]> _specVariants = [];

    private void InsertCatalogue(List<ProductSpec> specs)
    {
        _variantProduct = new int[variantTarget + 1];
        _variantPrice = new long[variantTarget + 1];
        _variantCost = new long[variantTarget + 1];
        _onHand = new int[variantTarget + 1];
        _lastAt = new DateTime[variantTarget + 1];
        _needsFix = new bool[variantTarget + 1];
        _variantCreateDay = new int[variantTarget + 1];
        _alive = new int[variantTarget + 1];
        var skus = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _specVariants = [];
        var productId = 0;
        foreach (var spec in specs)
        {
            productId++;
            var type = _types[spec.TypeIndex];
            var created = Db.Utc(TimeZoneInfo.ConvertTimeToUtc(_start.AddDays(spec.CreateDay).AddHours(8), TimeZoneInfo.Local));
            _insProduct.Run(productId, $"{spec.BrandName} {type.Name}, {spec.Model}", spec.Model, type.Id, type.CategoryId, spec.BrandId, null, spec.CostCents * _scale, spec.PriceCents * _scale, 3, 1, created, created);
            var ids = new int[spec.Variants.Count];
            var n = 0;
            foreach (var v in spec.Variants)
            {
                var id = ++_variants;
                var baseSku = string.Join('-', new[] { type.Code, v.ColorCode, v.SizeCode }.Where(p => p.Length > 0));
                var count = skus.GetValueOrDefault(baseSku) + 1;
                skus[baseSku] = count;
                var sku = count == 1 ? baseSku : $"{baseSku}-{count}";
                var supplier = _rng.NextDouble() < 0.6 ? "7" + _rng.NextInt64(100_000_000_000, 999_999_999_999).ToString(CultureInfo.InvariantCulture) : null;
                _insVariant.Run(id, productId, v.SizeId == 0 ? null : v.SizeId, v.ColorId, sku, InternalBarcode.FromSequence(id), supplier, null, null, 0, 0, 1, created, created);
                _variantProduct[id] = productId;
                _variantPrice[id] = spec.PriceCents;
                _variantCost[id] = spec.CostCents;
                _variantCreateDay[id] = spec.CreateDay;
                ids[n++] = id;
            }

            _specVariants.Add(ids);
        }
    }

    private int PickVariant()
    {
        if (_aliveCount == 0)
        {
            return 0;
        }

        var window = Math.Min(_aliveCount, 1500);
        var index = _rng.NextDouble() < 0.25
            ? _aliveCount - 1 - _rng.Next(window)
            : (int)(_aliveCount * Math.Pow(_rng.NextDouble(), 1.8));
        return _alive[Math.Min(index, _aliveCount - 1)];
    }

    private int PickStaff() => _rng.NextDouble() < 0.92 ? _cashiers[_rng.Next(_cashiers.Count)] : _managers[_rng.Next(_managers.Count)];

    private int PickStocker() => _rng.NextDouble() < 0.5 ? _ownerId : _managers[_rng.Next(_managers.Count)];

    /// <summary>Appends one movement and updates the cached on-hand, as StockLedger does.</summary>
    private void Move(int variant, string type, int change, long costCents, long priceCents, int? saleId, int? returnId, int? adjustmentId, string? description, int user, DateTime at)
    {
        _onHand[variant] += change;
        if (_onHand[variant] < 0)
        {
            _needsFix[variant] = true;
        }
        else if (adjustmentId is not null)
        {
            _needsFix[variant] = false;
        }

        _lastAt[variant] = at;
        var cost = costCents == 0 ? _variantCost[variant] : costCents;
        var price = priceCents == 0 ? _variantPrice[variant] : priceCents;
        _insMovement.Run(++_movementId, variant, type, change, _onHand[variant], cost * _scale, price * _scale, _locationId, saleId, returnId, adjustmentId, description, user, Db.Utc(at));
        _movementCount++;
    }

    private void Restock(int variant, int need, int sec)
    {
        if (_onHand[variant] >= need)
        {
            return;
        }

        if (_rng.NextDouble() < 0.12)
        {
            return; // sold without stock; a later adjustment corrects it
        }

        Move(variant, "add", need - _onHand[variant] + _rng.Next(3, 13), 0, 0, null, null, null, null, PickStocker(), At(sec));
    }

    private void DoSale(int sec, PriorityQueue<Evt, (int, long)> queue, ref long seq)
    {
        var roll = _rng.NextDouble();
        var count = roll < 0.22 ? 1 : roll < 0.48 ? 2 : roll < 0.70 ? 3 : roll < 0.85 ? 4 : roll < 0.93 ? 5 : roll < 0.97 ? 6 : 7;
        var sale = new SaleRef { SaleId = ++_saleId, UserId = PickStaff() };
        var chosen = new HashSet<int>();
        var lineNo = 0;
        long subtotal = 0;
        for (var i = 0; i < count; i++)
        {
            var variant = PickVariant();
            if (variant == 0 || !chosen.Add(variant))
            {
                continue;
            }

            var qr = _rng.NextDouble();
            var qty = qr < 0.84 ? 1 : qr < 0.96 ? 2 : 3;
            sale.Lines.Add(new Line { ItemId = ++_saleItemId, Variant = variant, Qty = qty, Price = _variantPrice[variant], Cost = _variantCost[variant] });
            subtotal += _variantPrice[variant] * qty;
            lineNo++;
        }

        if (sale.Lines.Count == 0)
        {
            _saleId--;
            return;
        }

        sale.DiscountPct = _rng.NextDouble() < 0.25 ? new[] { 5, 10, 15, 20 }[_rng.Next(4)] : 0;
        var discount = (long)Math.Round(subtotal * sale.DiscountPct / 100.0, MidpointRounding.AwayFromZero);
        var net = subtotal - discount;
        var tax = net - (long)Math.Round(net / 1.16, MidpointRounding.AwayFromZero);
        var soldAt = At(sec);
        _insSale.Run(sale.SaleId, sale.SaleId.ToString("D6", CultureInfo.InvariantCulture), Db.Utc(soldAt), sale.UserId, "Completed", _baseCurrency, sale.DiscountPct * 10_000L, 160_000L, "Included", subtotal * _scale, discount * _scale, tax * _scale, net * _scale, 0L);
        var n = 0;
        foreach (var line in sale.Lines)
        {
            _insItem.Run(line.ItemId, sale.SaleId, ++n, line.Variant, line.Qty, 0, line.Price * _scale, line.Cost * _scale);
        }

        Payments(sale.SaleId, net);
        foreach (var line in sale.Lines)
        {
            Restock(line.Variant, line.Qty, sec);
            Move(line.Variant, "sale", -line.Qty, line.Cost, line.Price, sale.SaleId, null, null, null, sale.UserId, soldAt);
        }

        var r = _rng.NextDouble();
        if (r < 0.007 && sec + 3600 < Close)
        {
            queue.Enqueue(new Evt(EvVoid, sale), (sec + _rng.Next(300, 3300), seq++));
        }
        else if (r < 0.007 + 0.035)
        {
            var k = _rng.NextDouble() < 0.4 ? 0 : _rng.Next(1, 15);
            if (k == 0 && sec + 5400 < Close)
            {
                queue.Enqueue(new Evt(EvReturn, sale), (sec + _rng.Next(1800, 5000), seq++));
            }
            else if (_day + Math.Max(k, 1) < _futureReturns.Length)
            {
                _futureReturns[_day + Math.Max(k, 1)].Add(sale);
            }
        }
    }

    private void Payments(int saleId, long netCents)
    {
        var r = _rng.NextDouble();
        if (r < 0.10)
        {
            var cash = (long)(netCents * (0.3 + _rng.NextDouble() * 0.4));
            Pay(saleId, 1, _baseCurrency, cash, 1);
            Pay(saleId, 2, _baseCurrency, netCents - cash, 1);
            return;
        }

        var m = _rng.NextDouble();
        var method = m < 0.35 ? 1 : m < 0.75 ? 2 : m < 0.85 ? 3 : m < 0.93 ? 6 : m < 0.98 ? 4 : 5;
        var foreign = r < 0.32 || method == 6 || (method == 3 && _rng.NextDouble() < 0.5);
        if (!foreign)
        {
            Pay(saleId, method, _baseCurrency, netCents, 1);
            return;
        }

        var f = _rng.NextDouble();
        if (f < 0.7) { Pay(saleId, method, _vesCurrency, netCents, (decimal)_ves); }
        else if (f < 0.9) { Pay(saleId, method, _copCurrency, netCents, (decimal)_cop); }
        else { Pay(saleId, method, _eurCurrency, netCents, (decimal)_eur); }
    }

    private void Pay(int? saleId, int method, int currency, long baseCents, decimal rate, int? returnId = null, string direction = "in")
    {
        var amount = Math.Round(baseCents / 100m * rate, 2, MidpointRounding.AwayFromZero);
        _insPayment.Run(++_paymentId, saleId, returnId, method, currency, (long)(amount * 10_000m), (long)(rate * 10_000m), baseCents * _scale, direction);
    }

    private void DoVoid(SaleRef sale, int sec)
    {
        var approver = _managers[_rng.Next(_managers.Count)];
        var at = At(sec);
        string[] reasons = ["Wrong item scanned", "Customer changed mind", "Pricing error", "Duplicate sale", "Wrong payment method"];
        var reason = reasons[_rng.Next(reasons.Length)];
        _updSaleVoid.Run(reason, approver, Db.Utc(at), sale.SaleId);
        foreach (var line in sale.Lines)
        {
            Move(line.Variant, "return", line.Qty - line.Returned, line.Cost, line.Price, sale.SaleId, null, null, "Voided sale", sale.UserId, at);
        }

        _insAudit.Run(++_auditId, "sale_voided", "sales", sale.SaleId.ToString(CultureInfo.InvariantCulture), "status", "Completed", "Voided", sale.UserId, approver, Db.Utc(at));
        sale.Voided = true;
    }

    private void DoReturn(SaleRef sale, int sec)
    {
        if (sale.Voided)
        {
            return;
        }

        var candidates = sale.Lines.Where(l => l.Returned < l.Qty).ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        var returnId = ++_returnId;
        var exchange = _rng.NextDouble() < 0.28;
        var at = At(sec);
        string[] reasons = ["Wrong size", "Defective", "Changed mind", "Not as described", "Gift return"];
        var reason = reasons[_rng.Next(reasons.Length)];
        var picked = candidates.OrderBy(_ => _rng.Next()).Take(candidates.Count > 1 && _rng.NextDouble() < 0.25 ? 2 : 1).ToList();
        long refund = 0;
        foreach (var l in picked)
        {
            refund += (long)Math.Round(l.Price * (100 - sale.DiscountPct) / 100.0, MidpointRounding.AwayFromZero);
        }

        var user = PickStaff();
        _insReturn.Run(returnId, "R-" + returnId.ToString("D6", CultureInfo.InvariantCulture), sale.SaleId, user, exchange ? "exchange" : "refund", reason, null, refund * _scale, 0, Db.Utc(at));
        foreach (var l in picked)
        {
            _insReturnItem.Run(returnId, l.Variant, l.ItemId, 1, l.Price * _scale);
            _updItemReturned.Run(1, l.ItemId);
            l.Returned++;
            Move(l.Variant, "return", 1, l.Cost, l.Price, sale.SaleId, returnId, null, reason, user, at);
        }

        long addSub = 0, addTax = 0;
        if (exchange)
        {
            foreach (var l in picked)
            {
                var other = PickVariant();
                if (other == 0 || sale.Lines.Any(x => x.Variant == other))
                {
                    continue;
                }

                var line = new Line { ItemId = ++_saleItemId, Variant = other, Qty = 1, Price = _variantPrice[other], Cost = _variantCost[other] };
                sale.Lines.Add(line);
                _insItem.Run(line.ItemId, sale.SaleId, sale.Lines.Count, other, 1, 0, line.Price * _scale, line.Cost * _scale);
                Restock(other, 1, sec);
                Move(other, "sale", -1, line.Cost, line.Price, sale.SaleId, returnId, null, null, user, at);
                addSub += line.Price;
                addTax += line.Price - (long)Math.Round(line.Price / 1.16, MidpointRounding.AwayFromZero);
                Pay(null, 1, _baseCurrency, line.Price, 1, returnId, "in");
            }
        }

        Pay(null, 1, _baseCurrency, refund, 1, returnId, "refund");
        var status = sale.Lines.All(l => l.Returned >= l.Qty) ? "Returned" : "Completed";
        sale.Status = status;
        _updSaleReturn.Run(refund * _scale, addSub * _scale, addTax * _scale, addSub * _scale, status, sale.SaleId);
    }

    private void DoNoReceiptReturn(int sec)
    {
        var variant = PickVariant();
        if (variant == 0)
        {
            return;
        }

        var returnId = ++_returnId;
        var at = At(sec);
        var user = PickStaff();
        _insReturn.Run(returnId, "R-" + returnId.ToString("D6", CultureInfo.InvariantCulture), null, user, "refund", "No receipt", null, _variantPrice[variant] * _scale, 1, Db.Utc(at));
        _insReturnItem.Run(returnId, variant, null, 1, _variantPrice[variant] * _scale);
        Move(variant, "return", 1, 0, 0, null, returnId, null, "No receipt", user, at);
        Pay(null, 1, _baseCurrency, _variantPrice[variant], 1, returnId, "refund");
    }

    /// <summary>After closing: corrections for variants sold without stock, then stock-take adjustments until the day's share of the movement target is reached.</summary>
    private void EndOfDay()
    {
        _adjustmentSec = Close + 1800;
        var negatives = new List<int>();
        for (var i = 0; i < _aliveCount && negatives.Count < 60; i++)
        {
            // Cheap scan limited to a rotating window keeps the day loop fast.
        }

        var window = Math.Min(_aliveCount, 4000);
        for (var i = 0; i < window; i++)
        {
            var v = _alive[_aliveCount - 1 - i];
            if (_needsFix[v])
            {
                negatives.Add(v);
            }
        }

        for (var i = 0; i < 400 && negatives.Count < 40; i++)
        {
            var v = _alive[_rng.Next(Math.Max(1, _aliveCount))];
            if (_needsFix[v] && !negatives.Contains(v))
            {
                negatives.Add(v);
            }
        }

        if (negatives.Count > 0)
        {
            Adjust("sold_without_stock", "correction", negatives.Take(60).Select(v => (v, -_onHand[v] + _rng.Next(0, 4))).ToList());
        }

        var need = (long)(movementTarget * _cumWeight[_day]) - _movementCount;
        var guard = 0;
        while (need > 8 && guard++ < 400 && _aliveCount > 0)
        {
            var lines = (int)Math.Min(need, _rng.Next(8, 60));
            var r = _rng.NextDouble();
            var kind = r < 0.62 ? "recount" : r < 0.82 ? "damaged" : "lost";
            var picked = new List<(int, int)>();
            var seen = new HashSet<int>();
            for (var tries = 0; tries < lines * 3 && picked.Count < lines; tries++)
            {
                var v = _alive[_rng.Next(_aliveCount)];
                if (!seen.Add(v))
                {
                    continue;
                }

                if (kind == "recount")
                {
                    var change = _rng.Next(-4, 7);
                    if (change != 0 && _onHand[v] + change >= 0)
                    {
                        picked.Add((v, change));
                    }
                }
                else if (_onHand[v] > 0)
                {
                    picked.Add((v, -Math.Min(_onHand[v], _rng.Next(1, 4))));
                }
            }

            if (picked.Count == 0)
            {
                continue;
            }

            Adjust(kind, kind == "recount" ? "recount" : kind == "damaged" ? "defect" : "lost", picked);
            need = (long)(movementTarget * _cumWeight[_day]) - _movementCount;
        }
    }

    private void Adjust(string adjustmentType, string movementType, List<(int Variant, int Change)> lines)
    {
        var user = PickStocker();
        var at = At(_adjustmentSec++);
        var id = (int)++_adjustmentId;
        _insAdjustment.Run(id, adjustmentType, adjustmentType == "damaged" ? "Damaged in store" : adjustmentType == "lost" ? "Not found at count" : null, null, user, Db.Utc(at));
        foreach (var (variant, change) in lines)
        {
            Move(variant, movementType, change, 0, 0, null, null, id, null, user, at);
        }

        var net = lines.Sum(l => l.Change);
        _insAudit.Run(++_auditId, "stock_adjusted", "stock_adjustments", id.ToString(CultureInfo.InvariantCulture), adjustmentType, null, $"{lines.Count} variants, net {net:+#;-#;0}", user, null, Db.Utc(at));
    }

    private void Finish()
    {
        Console.WriteLine("writing cached on-hand and counters...");
        using (var tx = c.BeginTransaction())
        {
            var update = new Stmt(c, "UPDATE product_variants SET on_hand_quantity = $0, needs_stock_correction = $1, updated_at = $2 WHERE variant_id = $3", 4).Transaction(tx);
            for (var v = 1; v <= _variants; v++)
            {
                update.Run(_onHand[v], _needsFix[v] ? 1 : 0, Db.Utc(_lastAt[v] == default ? DateTime.UtcNow : _lastAt[v]), v);
            }

            new Stmt(c, "UPDATE number_counters SET last_value = $0 WHERE counter_name = $1", 2).Transaction(tx).Run((long)_saleId, "receipt");
            new Stmt(c, "UPDATE number_counters SET last_value = $0 WHERE counter_name = $1", 2).Transaction(tx).Run((long)_returnId, "return");
            tx.Commit();
        }

        Console.WriteLine("checkpoint...");
        Db.Exec(c, "PRAGMA wal_checkpoint(TRUNCATE)");
        Db.Exec(c, "PRAGMA synchronous=NORMAL");
        Console.WriteLine($"sales {_saleId:N0}, returns {_returnId:N0}, movements {_movementCount:N0}, adjustments {_adjustmentId:N0}, variants {_variants:N0}");
    }
}

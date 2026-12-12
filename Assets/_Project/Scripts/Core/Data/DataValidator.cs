using System;
using System.Collections.Generic;

namespace SofaSoGood.Core.Data
{
    /// <summary>로드된 DataSet의 참조 무결성과 값 범위를 검사한다.</summary>
    public static class DataValidator
    {
        /// <summary>모든 검사를 돌리고 오류 목록을 돌려준다. 비어 있으면 통과.</summary>
        public static List<DataError> Validate(DataSet d)
        {
            var e = new List<DataError>();
            if (d == null) return e;
            ValidateProcesses(d, e);
            ValidateProducts(d, e);
            ValidateFactories(d, e);
            ValidateConfig(d, e);
            ValidateWorkers(d, e);
            ValidateClients(d, e);
            ValidateOffers(d, e);
            ValidateEvents(d, e);
            ValidateBalance(d, e);
            ValidateModels(d, e);
            ValidateRetailers(d, e);
            return e;
        }

        const string C = DataLoader.ConfigFile;

        static void ValidateConfig(DataSet d, List<DataError> e)
        {
            var c = d.Config;
            if (c == null) return;
            Positive(e, C, "secondsPerDay", c.SecondsPerDay);
            Positive(e, C, "daysPerWeek", c.DaysPerWeek);
            Positive(e, C, "weeksPerMonth", c.WeeksPerMonth);
            Positive(e, C, "monthsPerYear", c.MonthsPerYear);
            Positive(e, C, "simStep", c.SimStep);
            Positive(e, C, "maxStepsPerFrame", c.MaxStepsPerFrame);
            Positive(e, C, "maxFrameDelta", c.MaxFrameDelta);
            Positive(e, C, "endingYear", c.EndingYear);
            Positive(e, C, "debugSpeed", c.DebugSpeed);
            Positive(e, C, "debugCashAmount", c.DebugCashAmount);
            NonNegative(e, C, "startCash", c.StartCash);
            if (c.StartWorkers < 1) e.Add(new DataError(DataErrorCodes.OutOfRange, C, "startWorkers", c.StartWorkers.ToString()));
            Positive(e, C, "bankruptcyMonths", c.BankruptcyMonths);
            if (c.Speeds == null || c.Speeds.Length == 0)
                e.Add(new DataError(DataErrorCodes.Empty, C, "speeds"));
            else
            {
                for (int i = 0; i < c.Speeds.Length; i++)
                    if (c.Speeds[i] < 0) e.Add(new DataError(DataErrorCodes.OutOfRange, C, $"speeds[{i}]", c.Speeds[i].ToString()));
                if (c.DefaultSpeedIndex < 0 || c.DefaultSpeedIndex >= c.Speeds.Length)
                    e.Add(new DataError(DataErrorCodes.OutOfRange, C, "defaultSpeedIndex", c.DefaultSpeedIndex.ToString()));
            }
            if (string.IsNullOrEmpty(c.CurrencySymbolKey))
                e.Add(new DataError(DataErrorCodes.Empty, C, "currencySymbolKey"));
            if (c.NoticeSeconds <= 0)
                e.Add(new DataError(DataErrorCodes.OutOfRange, C, "noticeSeconds", c.NoticeSeconds.ToString()));

            var f = d.Factory(c.StartFactory);
            if (f == null)
                e.Add(new DataError(DataErrorCodes.UnknownRef, C, "startFactory", c.StartFactory));
            else if (c.StartWorkers > f.WorkerCap)
                e.Add(new DataError(DataErrorCodes.OutOfRange, C, "startWorkers", $"{c.StartWorkers} > workerCap {f.WorkerCap}"));
            if (f != null && c.StartAssignments != null)
            {
                for (int i = 0; i < c.StartAssignments.Length; i++)
                {
                    string a = c.StartAssignments[i];
                    if (a == null) continue;
                    bool found = false;
                    foreach (var st in f.Stations) if (st.Id == a) found = true;
                    if (!found) e.Add(new DataError(DataErrorCodes.UnknownRef, C, $"startAssignments[{i}]", a));
                }
            }

            if (c.RentPerMonth == null)
                e.Add(new DataError(DataErrorCodes.Empty, C, "rentPerMonth"));
            else
            {
                foreach (var kv in c.RentPerMonth)
                {
                    if (d.Factory(kv.Key) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, C, "rentPerMonth", kv.Key));
                    NonNegative(e, C, $"rentPerMonth[{kv.Key}]", kv.Value);
                }
                foreach (var fac in d.Factories)
                    if (fac?.Id != null && !c.RentPerMonth.ContainsKey(fac.Id))
                        e.Add(new DataError(DataErrorCodes.MissingId, C, "rentPerMonth", fac.Id));
            }
        }

        static void ValidateProcesses(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.ProcessesFile;
            if (d.Processes.Count == 0) e.Add(new DataError(DataErrorCodes.Empty, F));
            var ids = new HashSet<string>();
            for (int i = 0; i < d.Processes.Count; i++)
            {
                var p = d.Processes[i];
                if (!CheckId(e, F, $"[{i}]", p?.Id, ids)) continue;
                RequireKey(e, F, $"[{p.Id}].nameKey", p.NameKey);
                RequireKey(e, F, $"[{p.Id}].doneStage", p.DoneStage);
            }
        }

        static void ValidateProducts(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.ProductsFile;
            if (d.Products.Count == 0) e.Add(new DataError(DataErrorCodes.Empty, F));
            var ids = new HashSet<string>();
            for (int i = 0; i < d.Products.Count; i++)
            {
                var p = d.Products[i];
                if (!CheckId(e, F, $"[{i}]", p?.Id, ids)) continue;
                RequireKey(e, F, $"[{p.Id}].nameKey", p.NameKey);
                if (p.Size != "small" && p.Size != "large")
                    e.Add(new DataError(DataErrorCodes.Unsupported, F, $"[{p.Id}].size", p.Size));
                CheckRange(e, F, $"[{p.Id}].subcontractFee", p.SubcontractFee, 1);
                if (p.Route == null || p.Route.Length == 0)
                {
                    e.Add(new DataError(DataErrorCodes.Empty, F, $"[{p.Id}].route"));
                    continue;
                }
                var seen = new HashSet<string>();
                for (int s = 0; s < p.Route.Length; s++)
                {
                    var st = p.Route[s];
                    string w = $"[{p.Id}].route[{s}]";
                    if (st == null) { e.Add(new DataError(DataErrorCodes.Empty, F, w)); continue; }
                    if (d.Process(st.Process) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, w + ".process", st.Process));
                    else if (!seen.Add(st.Process)) e.Add(new DataError(DataErrorCodes.DuplicateId, F, w + ".process", st.Process));
                    Positive(e, F, w + ".baseTime", st.BaseTime);
                    Positive(e, F, w + ".requiredWorkers", st.RequiredWorkers);
                }
                Positive(e, F, $"[{p.Id}].palletCap", p.PalletCap);
                Positive(e, F, $"[{p.Id}].loadCap[packed].floor", p.FloorStackCap);
                Positive(e, F, $"[{p.Id}].loadCap[assembled].floor", p.AssembledStackCap);
                if (p.Handling != null)
                {
                    var h = p.Handling;
                    foreach (var (k, v) in new[] { ("loadAssemble", h.LoadAssemble), ("dropAssembled", h.DropAssembled), ("loadPack", h.LoadPack), ("dropPacked", h.DropPacked), ("loadTruck", h.LoadTruck) })
                        if (v != 1 && v != 2) e.Add(new DataError(DataErrorCodes.OutOfRange, F, $"[{p.Id}].handling.{k}", v.ToString()));
                }
                if (p.LoadCap != null)
                    foreach (var kv in p.LoadCap)
                    {
                        if (kv.Value == null) { e.Add(new DataError(DataErrorCodes.Empty, F, $"[{p.Id}].loadCap[{kv.Key}]")); continue; }
                        if (kv.Key != "raw" && !d.Processes.Exists(x => x?.DoneStage == kv.Key)) e.Add(new DataError(DataErrorCodes.UnknownRef, F, $"[{p.Id}].loadCap", kv.Key));
                        NonNegative(e, F, $"[{p.Id}].loadCap[{kv.Key}].cart", kv.Value.Cart);
                        NonNegative(e, F, $"[{p.Id}].loadCap[{kv.Key}].floor", kv.Value.Floor);
                    }
                if (p.HandCarryMax != null)
                    foreach (var kv in p.HandCarryMax) NonNegative(e, F, $"[{p.Id}].handCarryMax[{kv.Key}]", kv.Value);
            }
        }

        static void ValidateFactories(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.FactoriesFile;
            if (d.Factories.Count == 0) e.Add(new DataError(DataErrorCodes.Empty, F));
            var ids = new HashSet<string>();
            for (int i = 0; i < d.Factories.Count; i++)
            {
                var f = d.Factories[i];
                if (!CheckId(e, F, $"[{i}]", f?.Id, ids)) continue;
                string w = $"[{f.Id}]";
                RequireKey(e, F, w + ".nameKey", f.NameKey);
                Positive(e, F, w + ".gridW", f.GridW);
                Positive(e, F, w + ".gridH", f.GridH);
                Positive(e, F, w + ".workerCap", f.WorkerCap);
                Positive(e, F, w + ".maxActiveOrders", f.MaxActiveOrders);
                if (f.GridW <= 0 || f.GridH <= 0) continue;

                // 걸을 수 없는 칸: 기계·작업대와 벽
                var blocked = new Dictionary<GridPos, string>();
                if (f.Walls != null)
                    for (int k = 0; k < f.Walls.Length; k++)
                        Occupy(e, F, f, blocked, $"{w}.walls[{k}]", f.Walls[k], new GridPos(1, 1));

                var stationIds = new HashSet<string>();
                if (f.Stations == null || f.Stations.Length == 0) e.Add(new DataError(DataErrorCodes.Empty, F, w + ".stations"));
                else
                {
                    for (int s = 0; s < f.Stations.Length; s++)
                    {
                        var st = f.Stations[s];
                        if (!CheckId(e, F, $"{w}.stations[{s}]", st?.Id, stationIds)) continue;
                        string sw = $"{w}.stations[{st.Id}]";
                        if (d.Process(st.Process) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, sw + ".process", st.Process));
                        Occupy(e, F, f, blocked, sw, st.Pos, st.Footprint);
                        if (st.Slots == 0) e.Add(new DataError(DataErrorCodes.Empty, F, sw + ".operatorSpots"));
                        else
                        {
                            // 작업자 자리는 작업대 위·아래 변(키패드 8·2) 중 그 스테이션이 허용한 변에만 (4·6·대각선 금지)
                            if (st.OperatorSides == null || st.OperatorSides.Length == 0) e.Add(new DataError(DataErrorCodes.Empty, F, sw + ".operatorSides"));
                            else
                                for (int k = 0; k < st.OperatorSides.Length; k++)
                                    if (st.OperatorSides[k] != 8 && st.OperatorSides[k] != 2)
                                        e.Add(new DataError(DataErrorCodes.OutOfRange, F, $"{sw}.operatorSides[{k}]", st.OperatorSides[k].ToString()));
                            for (int k = 0; k < st.OperatorSpots.Length; k++)
                            {
                                int side = OperatorSide(st.Pos, st.Footprint, st.OperatorSpots[k]);
                                if (side == 0) e.Add(new DataError(DataErrorCodes.BadRange, F, $"{sw}.operatorSpots[{k}]", st.OperatorSpots[k] + " not on side 8/2"));
                                else if (st.OperatorSides != null && Array.IndexOf(st.OperatorSides, side) < 0)
                                    e.Add(new DataError(DataErrorCodes.BadRange, F, $"{sw}.operatorSpots[{k}]", $"{st.OperatorSpots[k]} on side {side}, not in operatorSides"));
                            }
                        }
                    }
                }

                // 물건을 놓는 자리(대차·파렛트·내려놓는 자리·출고 칸)는 서로 겹치지 않고, 기계 칸이 아니다
                var placed = new Dictionary<GridPos, string>();
                var cartSpots = new HashSet<GridPos>();
                void Place(string where, GridPos p, bool cartSpot)
                {
                    if (!InGrid(f, p)) { e.Add(new DataError(DataErrorCodes.OutOfGrid, F, where, p.ToString())); return; }
                    if (blocked.TryGetValue(p, out var b)) e.Add(new DataError(DataErrorCodes.Overlap, F, where, $"{p} ↔ {b}"));
                    if (placed.TryGetValue(p, out var o)) e.Add(new DataError(DataErrorCodes.Overlap, F, where, $"{p} ↔ {o}"));
                    else placed[p] = where;
                    if (cartSpot) cartSpots.Add(p);
                }

                if (f.MaterialIn == null) e.Add(new DataError(DataErrorCodes.Empty, F, w + ".materialIn"));
                else
                {
                    OutsideGrid(e, F, f, w + ".materialIn.truckPos", f.MaterialIn.TruckPos);
                    if (f.MaterialIn.PalletSpots == null || f.MaterialIn.PalletSpots.Length == 0)
                        e.Add(new DataError(DataErrorCodes.Empty, F, w + ".materialIn.palletSpots"));
                    else
                        for (int k = 0; k < f.MaterialIn.PalletSpots.Length; k++)
                            Place($"{w}.materialIn.palletSpots[{k}]", f.MaterialIn.PalletSpots[k], false);
                    if (f.MaterialIn.StageCells != null)
                        for (int k = 0; k < f.MaterialIn.StageCells.Length; k++)
                            Place($"{w}.materialIn.stageCells[{k}]", f.MaterialIn.StageCells[k], true);
                }
                if (f.Outbound == null || f.Outbound.Cells == null || f.Outbound.Cells.Length == 0)
                    e.Add(new DataError(DataErrorCodes.Empty, F, w + ".outbound.cells"));
                else
                    for (int k = 0; k < f.Outbound.Cells.Length; k++)
                    {
                        var cell = f.Outbound.Cells[k];
                        Place($"{w}.outbound.cells[{k}]", cell, true);
                        // 출고 칸은 손으로 들어 오는 작업대(포장대)와 한 칸 이상 떨어져 있어야 한다
                        if (f.Stations == null) continue;
                        foreach (var st in f.Stations)
                        {
                            if (st == null || string.IsNullOrEmpty(st.InputFrom)) continue;
                            int dx = System.Math.Max(0, System.Math.Max(st.Pos.X - cell.X, cell.X - (st.Pos.X + System.Math.Max(1, st.Footprint.X) - 1)));
                            int dy = System.Math.Max(0, System.Math.Max(st.Pos.Y - cell.Y, cell.Y - (st.Pos.Y + System.Math.Max(1, st.Footprint.Y) - 1)));
                            if (System.Math.Max(dx, dy) < 2) e.Add(new DataError(DataErrorCodes.BadRange, F, $"{w}.outbound.cells[{k}]", $"{cell} too close to {st.Id}"));
                        }
                    }
                if (f.DockOut == null) e.Add(new DataError(DataErrorCodes.Empty, F, w + ".dockOut"));
                else OutsideGrid(e, F, f, w + ".dockOut.truckPos", f.DockOut.TruckPos);

                if (f.Stations != null)
                {
                    foreach (var st in f.Stations)
                    {
                        if (st?.Id == null) continue;
                        string sw = $"{w}.stations[{st.Id}]";
                        bool hasInCart = st.InputCart.HasValue, hasFrom = !string.IsNullOrEmpty(st.InputFrom);
                        if (!string.IsNullOrEmpty(st.LaneOf))
                        {
                            // 딸린 작업 자리: 같은 공정의 본 스테이션 투입 대차를 함께 쓴다
                            StationDef main = null;
                            foreach (var o in f.Stations) if (o?.Id == st.LaneOf && o != st) main = o;
                            if (main == null || main.Process != st.Process || !string.IsNullOrEmpty(main.LaneOf)) e.Add(new DataError(DataErrorCodes.UnknownRef, F, sw + ".laneOf", st.LaneOf));
                            if (hasInCart || hasFrom) e.Add(new DataError(DataErrorCodes.BadRange, F, sw + ".laneOf", "shares inputCart"));
                        }
                        else if (hasInCart == hasFrom)
                            e.Add(new DataError(DataErrorCodes.BadRange, F, sw + ".inputCart/inputFrom", "exactly one"));
                        bool hasOutCart = st.OutputCart.HasValue, hasDrop = st.DropSpots != null && st.DropSpots.Length > 0;
                        if (hasOutCart == hasDrop)
                            e.Add(new DataError(DataErrorCodes.BadRange, F, sw + ".outputCart/dropSpots", "exactly one"));
                        if (hasInCart) Place(sw + ".inputCart", st.InputCart.Value, true);
                        if (hasOutCart) Place(sw + ".outputCart", st.OutputCart.Value, true);
                        if (st.OutputCart2.HasValue)
                        {
                            if (!hasOutCart) e.Add(new DataError(DataErrorCodes.BadRange, F, sw + ".outputCart2", "needs outputCart"));
                            Place(sw + ".outputCart2", st.OutputCart2.Value, true);
                        }
                        if (hasDrop)
                            for (int k = 0; k < st.DropSpots.Length; k++) Place($"{sw}.dropSpots[{k}]", st.DropSpots[k], false);
                        if (hasFrom)
                        {
                            StationDef src = null;
                            foreach (var o in f.Stations) if (o?.Id == st.InputFrom) src = o;
                            if (src == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, sw + ".inputFrom", st.InputFrom));
                            else if (src.DropSpots == null || src.DropSpots.Length == 0)
                                e.Add(new DataError(DataErrorCodes.Empty, F, $"{w}.stations[{src.Id}].dropSpots", "inputFrom " + st.Id));
                        }
                    }
                }

                // 대차 시작 자리는 대차 자리이거나 빈 바닥 칸이고 겹치지 않는다
                if (f.Carts == null || f.Carts.Length == 0) e.Add(new DataError(DataErrorCodes.Empty, F, w + ".carts"));
                else
                {
                    var seenCarts = new HashSet<GridPos>();
                    for (int k = 0; k < f.Carts.Length; k++)
                    {
                        var p = f.Carts[k];
                        if (!InGrid(f, p) || (!cartSpots.Contains(p) && (blocked.ContainsKey(p) || placed.ContainsKey(p)))) e.Add(new DataError(DataErrorCodes.UnknownRef, F, $"{w}.carts[{k}]", p.ToString()));
                        else if (!seenCarts.Add(p)) e.Add(new DataError(DataErrorCodes.Overlap, F, $"{w}.carts[{k}]", p.ToString()));
                    }
                }

                // 사람이 서는 자리는 걸을 수 있어야 한다
                CheckSpots(e, F, f, blocked, w + ".materialIn.workSpots", f.MaterialIn?.WorkSpots);
                CheckSpots(e, F, f, blocked, w + ".outbound.workSpots", f.Outbound?.WorkSpots);
                CheckSpots(e, F, f, blocked, w + ".dockOut.workSpots", f.DockOut?.WorkSpots);
                if (f.Stations != null)
                    foreach (var st in f.Stations)
                        if (st != null) CheckSpots(e, F, f, blocked, $"{w}.stations[{st.Id}].operatorSpots", st.OperatorSpots);

                // 모든 자리가 서로 걸어서 이어져 있어야 한다
                CheckReachable(e, F, f, blocked, w, placed);

                // 모든 제품 경로의 공정마다 인원을 감당할 스테이션이 있어야 한다
                foreach (var p in d.Products)
                {
                    if (p?.Route == null) continue;
                    foreach (var step in p.Route)
                    {
                        if (step == null || d.Process(step.Process) == null) continue;
                        bool ok = false;
                        if (f.Stations != null)
                            foreach (var st in f.Stations)
                                if (st != null && st.Process == step.Process && st.Slots >= step.RequiredWorkers) { ok = true; break; }
                        if (!ok)
                            e.Add(new DataError(DataErrorCodes.MissingId, F, $"{w}.stations", $"{p.Id}:{step.Process} x{step.RequiredWorkers}"));
                    }
                }

                // 대차로 내보내는 공정의 단계마다 제품의 대차 적재 한도가 있어야 한다
                foreach (var p in d.Products)
                {
                    if (p?.Route == null) continue;
                    if (p.CartCapFor("raw") <= 0)
                        e.Add(new DataError(DataErrorCodes.MissingId, DataLoader.ProductsFile, $"[{p.Id}].loadCap", "raw"));
                    if (f.Stations == null) continue;
                    foreach (var step in p.Route)
                    {
                        var proc = step == null ? null : d.Process(step.Process);
                        if (proc == null) continue;
                        foreach (var st in f.Stations)
                            if (st != null && st.Process == step.Process && st.OutputCart.HasValue && p.CartCapFor(proc.DoneStage) <= 0)
                                e.Add(new DataError(DataErrorCodes.MissingId, DataLoader.ProductsFile, $"[{p.Id}].loadCap", proc.DoneStage));
                    }
                }
            }
        }

        /// <summary>p가 작업대 위 변(8)·아래 변(2)에 붙은 칸이면 8 또는 2, 아니면 0.</summary>
        public static int OperatorSide(GridPos pos, GridPos size, GridPos p)
        {
            int w = System.Math.Max(1, size.X), h = System.Math.Max(1, size.Y);
            if (p.X < pos.X || p.X >= pos.X + w) return 0;
            return p.Y == pos.Y - 1 ? 8 : p.Y == pos.Y + h ? 2 : 0;
        }

        /// <summary>p가 pos·size 사각형과 변을 맞댄(상하좌우) 칸인지. 사각형 안이나 대각선이면 false.</summary>
        public static bool EdgeAdjacent(GridPos pos, GridPos size, GridPos p)
        {
            int w = System.Math.Max(1, size.X), h = System.Math.Max(1, size.Y);
            bool inX = p.X >= pos.X && p.X < pos.X + w, inY = p.Y >= pos.Y && p.Y < pos.Y + h;
            if (inX && inY) return false;
            if (inX) return p.Y == pos.Y - 1 || p.Y == pos.Y + h;
            if (inY) return p.X == pos.X - 1 || p.X == pos.X + w;
            return false;
        }

        /// <summary>작업자 자리·물건 자리·하역 자리가 모두 첫 작업자 자리에서 걸어서 닿는지 (4방향).</summary>
        static void CheckReachable(List<DataError> e, string file, FactoryDef f, Dictionary<GridPos, string> blocked, string w, Dictionary<GridPos, string> placed)
        {
            var targets = new List<(GridPos, string)>();
            if (f.Stations != null)
                foreach (var st in f.Stations)
                    if (st?.OperatorSpots != null)
                        for (int k = 0; k < st.OperatorSpots.Length; k++) targets.Add((st.OperatorSpots[k], $"{w}.stations[{st.Id}].operatorSpots[{k}]"));
            foreach (var kv in placed) targets.Add((kv.Key, kv.Value));
            if (f.MaterialIn?.WorkSpots != null) foreach (var p in f.MaterialIn.WorkSpots) targets.Add((p, w + ".materialIn.workSpots"));
            if (f.Outbound?.WorkSpots != null) foreach (var p in f.Outbound.WorkSpots) targets.Add((p, w + ".outbound.workSpots"));
            if (targets.Count == 0) return;
            var start = targets[0].Item1;
            if (!InGrid(f, start) || blocked.ContainsKey(start)) return;
            var seen = new HashSet<GridPos> { start };
            var queue = new Queue<GridPos>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                foreach (var n in new[] { new GridPos(c.X + 1, c.Y), new GridPos(c.X - 1, c.Y), new GridPos(c.X, c.Y + 1), new GridPos(c.X, c.Y - 1) })
                    if (InGrid(f, n) && !blocked.ContainsKey(n) && seen.Add(n)) queue.Enqueue(n);
            }
            foreach (var (p, where) in targets)
                if (InGrid(f, p) && !blocked.ContainsKey(p) && !seen.Contains(p))
                    e.Add(new DataError(DataErrorCodes.Unreachable, file, where, p.ToString()));
        }

        static void ValidateWorkers(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.WorkersFile;
            var w = d.Workers;
            if (w == null) return;
            if (w.StatMin < 0 || w.StatMax > 100 || w.StatMin > w.StatMax)
                e.Add(new DataError(DataErrorCodes.BadRange, F, "statMin/statMax", $"{w.StatMin}..{w.StatMax}"));
            NonNegative(e, F, "salaryBase", w.SalaryBase);
            NonNegative(e, F, "salaryPerStatPoint", w.SalaryPerStatPoint);
            NonNegative(e, F, "severanceMonths", w.SeveranceMonths);
            NonNegative(e, F, "candidatesPerMonth", w.CandidatesPerMonth);
            Positive(e, F, "walkSpeedBase", w.WalkSpeedBase);
            NonNegative(e, F, "walkSpeedPerStamina", w.WalkSpeedPerStamina);
            Positive(e, F, "skillFactorMin", w.SkillFactorMin);
            NonNegative(e, F, "skillFactorRange", w.SkillFactorRange);
            Positive(e, F, "returnThreshold", w.ReturnThreshold);
            Positive(e, F, "decisionInterval", w.DecisionInterval);
            if (w.FirstMonthStaminaMin < 0 || w.FirstMonthStaminaMin > 100) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "firstMonthStaminaMin", w.FirstMonthStaminaMin.ToString()));
            if (string.IsNullOrEmpty(w.NamePoolKey)) e.Add(new DataError(DataErrorCodes.Empty, F, "namePoolKey"));
            else if (d.Names == null || d.Names.Count == 0)
                e.Add(new DataError(DataErrorCodes.Empty, DataLoader.NamesFile(w.NamePoolKey, d.NamesLocale ?? "?")));
        }

        static void ValidateClients(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.ClientsFile;
            if (d.Clients.Count == 0) e.Add(new DataError(DataErrorCodes.Empty, F));
            var ids = new HashSet<string>();
            for (int i = 0; i < d.Clients.Count; i++)
            {
                var c = d.Clients[i];
                if (!CheckId(e, F, $"[{i}]", c?.Id, ids)) continue;
                string w = $"[{c.Id}]";
                RequireKey(e, F, w + ".nameKey", c.NameKey);
                CheckRange(e, F, w + ".qty", c.Qty, 1);
                CheckRange(e, F, w + ".leadDays", c.LeadDays, 1);
                Positive(e, F, w + ".feeMultiplier", c.FeeMultiplier);
                if (c.DealType != "subcontract" && c.DealType != "store" && c.DealType != "direct") e.Add(new DataError(DataErrorCodes.Unsupported, F, w + ".dealType", c.DealType));
                // 픽업 트럭은 한 번에 전부 싣는다: 주문 하나가 출고 영역에 다 들어가야 한다
                if (c.Products != null)
                    foreach (var f in d.Factories)
                        foreach (var kv in c.Products)
                        {
                            int hold = kv.Value > 0 && f?.Outbound?.Cells != null && d.Product(kv.Key) != null ? f.Outbound.Cells.Length * d.Product(kv.Key).CartCapFor("packed") : 0;
                            if (hold > 0 && c.Qty.Max > hold) e.Add(new DataError(DataErrorCodes.OutOfRange, F, w + ".qty", $"{c.Qty.Max} > {f.Id} outbound {hold} ({kv.Key})"));
                        }
                if (c.Products == null || c.Products.Count == 0) e.Add(new DataError(DataErrorCodes.Empty, F, w + ".products"));
                else
                {
                    // 가중치 0은 "당분간 주문하지 않음" (M1 침대 공장: 협탁·책장 데이터는 남기고 0). 합은 1 이상이어야 한다
                    int total = 0;
                    foreach (var kv in c.Products)
                    {
                        if (d.Product(kv.Key) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, w + ".products", kv.Key));
                        NonNegative(e, F, $"{w}.products[{kv.Key}]", kv.Value);
                        total += System.Math.Max(0, kv.Value);
                    }
                    if (total <= 0) e.Add(new DataError(DataErrorCodes.OutOfRange, F, w + ".products", "0"));
                }
            }
        }

        static void ValidateOffers(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.OffersFile;
            var o = d.Offers;
            if (o == null) return;
            Positive(e, F, "meanDaysBetweenOffers", o.MeanDaysBetweenOffers);
            Positive(e, F, "offerExpireDays", o.OfferExpireDays);
            Positive(e, F, "maxOpenOffers", o.MaxOpenOffers);
            NonNegative(e, F, "materialTruckDelayDays", o.MaterialTruckDelayDays);
            NonNegative(e, F, "firstOfferOnDay", o.FirstOfferOnDay);
            var fo = o.FirstOffer;
            if (fo != null)
            {
                var c = d.Client(fo.Client);
                if (c == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, "firstOffer.client", fo.Client));
                if (d.Product(fo.Product) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, "firstOffer.product", fo.Product));
                if (fo.Qty.Min < 1 || fo.Qty.Max < fo.Qty.Min) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "firstOffer.qty", $"{fo.Qty.Min}..{fo.Qty.Max}"));
                if (fo.LeadDays.Min < 1 || fo.LeadDays.Max < fo.LeadDays.Min) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "firstOffer.leadDays", $"{fo.LeadDays.Min}..{fo.LeadDays.Max}"));
                NonNegative(e, F, "firstOffer.materialDelayDays", fo.MaterialDelayDays);
            }
        }

        static void ValidateEvents(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.EventsFile;
            var v = d.Events;
            if (v == null) return;
            if (v.Breakdown == null) e.Add(new DataError(DataErrorCodes.Empty, F, "breakdown"));
            else
            {
                Probability(e, F, "breakdown.dailyChancePerMachine", v.Breakdown.DailyChancePerMachine);
                NonNegative(e, F, "breakdown.repairCost", v.Breakdown.RepairCost);
                NonNegative(e, F, "breakdown.techArrivalDays", v.Breakdown.TechArrivalDays);
                NonNegative(e, F, "breakdown.repairDays", v.Breakdown.RepairDays);
            }
            if (v.Late == null) e.Add(new DataError(DataErrorCodes.Empty, F, "late"));
            else
            {
                NonNegative(e, F, "late.penaltyPerDay", v.Late.PenaltyPerDay);
                Probability(e, F, "late.maxPenalty", v.Late.MaxPenalty);
                Positive(e, F, "late.retryTruckEveryDays", v.Late.RetryTruckEveryDays);
            }
            if (v.Truck == null) e.Add(new DataError(DataErrorCodes.Empty, F, "truck"));
            else
            {
                Positive(e, F, "truck.pickupWaitDays", v.Truck.PickupWaitDays);
                NonNegative(e, F, "truck.loadSecondsPerUnit", v.Truck.LoadSecondsPerUnit);
                NonNegative(e, F, "truck.unloadSecondsPerUnit", v.Truck.UnloadSecondsPerUnit);
                Positive(e, F, "truck.loadCarryMax", v.Truck.LoadCarryMax);
            }
        }

        static void ValidateBalance(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.BalanceFile;
            var b = d.Balance;
            if (b == null) return;
            if (b.UnderstaffMultiplier < 1) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "understaffMultiplier", b.UnderstaffMultiplier.ToString()));
            NonNegative(e, F, "overstaffBonusPerWorker", b.OverstaffBonusPerWorker);
            var l = b.Logistics;
            if (l == null) { e.Add(new DataError(DataErrorCodes.Empty, F, "logistics")); return; }
            if (l.PullMinLoad <= 0 || l.PullMinLoad > 1) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "logistics.pullMinLoad", l.PullMinLoad.ToString()));
            NonNegative(e, F, "logistics.cartAttachSeconds", l.CartAttachSeconds);
            NonNegative(e, F, "logistics.cartLoadSecondsPerUnit", l.CartLoadSecondsPerUnit);
            NonNegative(e, F, "logistics.floorStackSecondsPerUnit", l.FloorStackSecondsPerUnit);
            NonNegative(e, F, "logistics.palletUnloadSeconds", l.PalletUnloadSeconds);
            Positive(e, F, "logistics.haulSpeedMultiplier", l.HaulSpeedMultiplier);
            Positive(e, F, "logistics.pairCarrySpeedMultiplier", l.PairCarrySpeedMultiplier);
            Positive(e, F, "logistics.soloLargeCarrySpeedMultiplier", l.SoloLargeCarrySpeedMultiplier);
            Positive(e, F, "logistics.towWaitSeconds", l.TowWaitSeconds);
            Positive(e, F, "logistics.towYieldSeconds", l.TowYieldSeconds);
            Positive(e, F, "logistics.clearRetrySeconds", l.ClearRetrySeconds);
            Positive(e, F, "logistics.clearStuckSeconds", l.ClearStuckSeconds);
            Positive(e, F, "logistics.rescueSeconds", l.RescueSeconds);
            NonNegative(e, F, "logistics.regripSeconds", l.RegripSeconds);
            NonNegative(e, F, "logistics.directCarryMaxTiles", l.DirectCarryMaxTiles);
            NonNegative(e, F, "logistics.handCarryTrips", l.HandCarryTrips);
            NonNegative(e, F, "logistics.keepSpareCarts", l.KeepSpareCarts);
            NonNegative(e, F, "logistics.ownerYieldSeconds", l.OwnerYieldSeconds);
            NonNegative(e, F, "logistics.waitForNextSeconds", l.WaitForNextSeconds);
            NonNegative(e, F, "logistics.nearWorkTiles", l.NearWorkTiles);
            NonNegative(e, F, "logistics.mergeMaxItems", l.MergeMaxItems);
            NonNegative(e, F, "logistics.stockMaxCarts", l.StockMaxCarts);
            Positive(e, F, "logistics.stallWarnSeconds", l.StallWarnSeconds);
            NonNegative(e, F, "logistics.prestageMaxItems", l.PrestageMaxItems);
            NonNegative(e, F, "logistics.prestageMaxCarts", l.PrestageMaxCarts);
            foreach (var size in new[] { "small", "large" })
            {
                if (l.CarrySpeedMultiplier == null || !l.CarrySpeedMultiplier.TryGetValue(size, out var m))
                    e.Add(new DataError(DataErrorCodes.MissingId, F, "logistics.carrySpeedMultiplier", size));
                else Positive(e, F, $"logistics.carrySpeedMultiplier[{size}]", m);
            }
            var money = b.Money;
            if (money == null) { e.Add(new DataError(DataErrorCodes.Empty, F, "money")); return; }
            var bands = money.ClerkMarginBands;
            if (bands == null || bands.Length != 3 || bands[0] > bands[1] || bands[1] > bands[2])
                e.Add(new DataError(DataErrorCodes.OutOfRange, F, "money.clerkMarginBands", bands == null ? "null" : string.Join(",", bands)));
            Positive(e, F, "money.clerkVariants", money.ClerkVariants);
        }

        static void ValidateModels(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.ModelsFile;
            var b = d.Business;
            if (b == null) return;
            if (b.Models == null || b.Models.Length == 0) e.Add(new DataError(DataErrorCodes.Empty, F, "models"));
            else
            {
                var ids = new HashSet<string>();
                foreach (var p in d.Products) if (p?.Id != null) ids.Add(p.Id); // 제품 ID와도 겹치면 안 된다
                for (int i = 0; i < b.Models.Length; i++)
                {
                    var m = b.Models[i];
                    if (!CheckId(e, F, $"models[{i}]", m?.Id, ids)) continue;
                    string w = $"models[{m.Id}]";
                    RequireKey(e, F, w + ".nameKey", m.NameKey);
                    Positive(e, F, w + ".materialCost", m.MaterialCost);
                    Positive(e, F, w + ".price", m.Price);
                    NonNegative(e, F, w + ".unlockOrders", m.UnlockOrders);
                    if (!IsHexColor(m.Color)) e.Add(new DataError(string.IsNullOrEmpty(m.Color) ? DataErrorCodes.Empty : DataErrorCodes.OutOfRange, F, w + ".color", m.Color));
                    ProductDef bp = null;
                    foreach (var p in d.Products) if (p?.Id == m.BaseProduct) bp = p;
                    if (bp == null) { e.Add(new DataError(DataErrorCodes.UnknownRef, F, w + ".baseProduct", m.BaseProduct)); continue; }
                    if (m.Times != null)
                        foreach (var kv in m.Times)
                        {
                            if (d.Process(kv.Key) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, w + ".times", kv.Key));
                            Positive(e, F, $"{w}.times[{kv.Key}]", kv.Value);
                        }
                    if (b.Stock != null && b.Stock.MaxPerModel > bp.FloorStackCap) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "stock.maxPerModel", $"{b.Stock.MaxPerModel} > {m.Id} floor {bp.FloorStackCap}"));
                }
            }
            if (b.LineupSlots == null) e.Add(new DataError(DataErrorCodes.Empty, F, "lineupSlots"));
            else
                foreach (var f in d.Factories)
                {
                    // 완성품 구역 한 칸에는 한 모델만 쌓으므로 슬롯은 칸 수를 넘지 않는다
                    if (f?.Id == null || !b.LineupSlots.TryGetValue(f.Id, out int n)) continue;
                    if (n < 0 || n > (f.Outbound?.Cells?.Length ?? 0)) e.Add(new DataError(DataErrorCodes.OutOfRange, F, $"lineupSlots[{f.Id}]", n.ToString()));
                }
            if (b.Freshness == null) e.Add(new DataError(DataErrorCodes.Empty, F, "freshness"));
            else { Probability(e, F, "freshness.monthlyDecay", b.Freshness.MonthlyDecay); Probability(e, F, "freshness.min", b.Freshness.Min); Probability(e, F, "freshness.monthlyRest", b.Freshness.MonthlyRest); }
            if (b.Stock == null) { e.Add(new DataError(DataErrorCodes.Empty, F, "stock")); return; }
            Positive(e, F, "stock.maxPerModel", b.Stock.MaxPerModel);
            if (b.Stock.BaseStockDefault < 0 || b.Stock.BaseStockDefault > b.Stock.MaxPerModel) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "stock.baseStockDefault", b.Stock.BaseStockDefault.ToString()));
            NonNegative(e, F, "stock.materialDelayDays", b.Stock.MaterialDelayDays);
            NonNegative(e, F, "stock.cashReserve", b.Stock.CashReserve);
        }

        static void ValidateRetailers(DataSet d, List<DataError> e)
        {
            const string F = DataLoader.RetailersFile;
            var r = d.Retail;
            if (r == null) return;
            var u = r.Rules;
            if (u == null) e.Add(new DataError(DataErrorCodes.Empty, F, "rules"));
            else
            {
                if (u.RelationStart < 0 || u.RelationStart > 100) e.Add(new DataError(DataErrorCodes.OutOfRange, F, "rules.relationStart", u.RelationStart.ToString()));
                NonNegative(e, F, "rules.cancelAfterDays", u.CancelAfterDays);
                if (u.Stages == null || u.Stages.Count == 0) e.Add(new DataError(DataErrorCodes.Empty, F, "rules.stages"));
                else
                    for (int i = 0; i < u.Stages.Count; i++)
                    {
                        var st = u.Stages[i];
                        string w = $"rules.stages[{i}]";
                        if (st == null) { e.Add(new DataError(DataErrorCodes.Empty, F, w)); continue; }
                        RequireKey(e, F, w + ".nameKey", st.NameKey);
                        Positive(e, F, w + ".interval", st.Interval);
                        NonNegative(e, F, w + ".qtyBonus", st.QtyBonus);
                        if (st.Min < 0 || st.Min > 100 || (i == 0 && st.Min != 0) || (i > 0 && u.Stages[i - 1] != null && st.Min <= u.Stages[i - 1].Min))
                            e.Add(new DataError(DataErrorCodes.BadRange, F, w + ".min", st.Min.ToString()));
                    }
                Positive(e, F, "rules.maxOpen", u.MaxOpen);
                if (u.HireHint == null) e.Add(new DataError(DataErrorCodes.Empty, F, "rules.hireHint"));
                else Positive(e, F, "rules.hireHint.backlogPerWorker", u.HireHint.BacklogPerWorker);
                Positive(e, F, "rules.pauseDays", u.PauseDays);
                if (u.PauseReturn < u.PauseBelow) e.Add(new DataError(DataErrorCodes.BadRange, F, "rules.pauseReturn", u.PauseReturn.ToString()));
            }
            if (r.Retailers == null || r.Retailers.Length == 0) { e.Add(new DataError(DataErrorCodes.Empty, F, "retailers")); return; }
            var ids = new HashSet<string>();
            for (int i = 0; i < r.Retailers.Length; i++)
            {
                var x = r.Retailers[i];
                if (!CheckId(e, F, $"retailers[{i}]", x?.Id, ids)) continue;
                string w = $"retailers[{x.Id}]";
                RequireKey(e, F, w + ".nameKey", x.NameKey);
                CheckRange(e, F, w + ".intervalWeeks", x.IntervalWeeks, 1);
                CheckRange(e, F, w + ".qty", x.Qty, 1);
                CheckRange(e, F, w + ".leadWeeks", x.LeadWeeks, 1);
                Positive(e, F, w + ".priceMultiplier", x.PriceMultiplier);
                NonNegative(e, F, w + ".unlockMonth", x.UnlockMonth);
                NonNegative(e, F, w + ".unlockOrders", x.UnlockOrders);
                if (x.Models == null || x.Models.Count == 0) { e.Add(new DataError(DataErrorCodes.Empty, F, w + ".models")); continue; }
                foreach (var kv in x.Models)
                {
                    if (d.Business != null && d.Business.Model(kv.Key) == null) e.Add(new DataError(DataErrorCodes.UnknownRef, F, w + ".models", kv.Key));
                    NonNegative(e, F, $"{w}.models[{kv.Key}]", kv.Value);
                }
            }
        }

        // ---- 공통 검사 ----

        static bool CheckId(List<DataError> e, string file, string where, string id, HashSet<string> seen)
        {
            if (string.IsNullOrEmpty(id)) { e.Add(new DataError(DataErrorCodes.MissingId, file, where)); return false; }
            if (!seen.Add(id)) { e.Add(new DataError(DataErrorCodes.DuplicateId, file, where, id)); return false; }
            return true;
        }

        /// <summary>"#RRGGBB" 형식인지.</summary>
        public static bool IsHexColor(string c)
        {
            if (c == null || c.Length != 7 || c[0] != '#') return false;
            for (int i = 1; i < 7; i++) if (!Uri.IsHexDigit(c[i])) return false;
            return true;
        }

        static void RequireKey(List<DataError> e, string file, string where, string key)
        {
            if (string.IsNullOrEmpty(key)) e.Add(new DataError(DataErrorCodes.Empty, file, where));
        }

        static void Positive(List<DataError> e, string file, string where, double v)
        {
            if (!(v > 0)) e.Add(new DataError(DataErrorCodes.OutOfRange, file, where, v.ToString()));
        }

        static void NonNegative(List<DataError> e, string file, string where, double v)
        {
            if (!(v >= 0)) e.Add(new DataError(DataErrorCodes.OutOfRange, file, where, v.ToString()));
        }

        static void Probability(List<DataError> e, string file, string where, double v)
        {
            if (!(v >= 0 && v <= 1)) e.Add(new DataError(DataErrorCodes.OutOfRange, file, where, v.ToString()));
        }

        static void CheckRange(List<DataError> e, string file, string where, IntRange r, int min)
        {
            if (r.Min < min || r.Max < r.Min) e.Add(new DataError(DataErrorCodes.BadRange, file, where, r.ToString()));
        }

        static bool InGrid(FactoryDef f, GridPos p) => p.X >= 0 && p.Y >= 0 && p.X < f.GridW && p.Y < f.GridH;

        static void OutsideGrid(List<DataError> e, string file, FactoryDef f, string where, GridPos p)
        {
            if (InGrid(f, p)) e.Add(new DataError(DataErrorCodes.OutOfRange, file, where, p + " (inside grid)"));
        }

        static void Occupy(List<DataError> e, string file, FactoryDef f, Dictionary<GridPos, string> blocked, string where, GridPos pos, GridPos size)
        {
            if (size.X <= 0 || size.Y <= 0) { e.Add(new DataError(DataErrorCodes.OutOfRange, file, where + ".footprint", size.ToString())); return; }
            for (int x = 0; x < size.X; x++)
                for (int y = 0; y < size.Y; y++)
                {
                    var p = new GridPos(pos.X + x, pos.Y + y);
                    if (!InGrid(f, p)) { e.Add(new DataError(DataErrorCodes.OutOfGrid, file, where, p.ToString())); continue; }
                    if (blocked.TryGetValue(p, out var other)) e.Add(new DataError(DataErrorCodes.Overlap, file, where, $"{p} = {other}"));
                    else blocked[p] = where;
                }
        }

        static void CheckSpots(List<DataError> e, string file, FactoryDef f, Dictionary<GridPos, string> blocked, string where, GridPos[] spots)
        {
            if (spots == null || spots.Length == 0) { e.Add(new DataError(DataErrorCodes.Empty, file, where)); return; }
            foreach (var p in spots)
            {
                if (!InGrid(f, p)) e.Add(new DataError(DataErrorCodes.OutOfGrid, file, where, p.ToString()));
                else if (blocked.TryGetValue(p, out var other)) e.Add(new DataError(DataErrorCodes.Overlap, file, where, $"{p} = {other}"));
            }
        }
    }
}

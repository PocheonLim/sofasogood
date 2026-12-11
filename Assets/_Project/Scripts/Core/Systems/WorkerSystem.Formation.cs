using System;
using System.Collections.Generic;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 2인 들기 대열 (SPEC 7.3 "2인 대열"): 물건 칸을 키패드 5로 볼 때 두 사람이 서는 칸. 양옆(8·2)이 기본이고, 막혔거나 걸음이 줄면
    /// 한쪽에 나란히(7·9, 1·3, 7·1, 9·3)나 길이 방향(4·6)으로 선다. 가는 길에 돌려 설 수도 있다. 사람·물건·사람이 모두 칸을 차지한다.
    /// </summary>
    public sealed partial class WorkerSystem
    {
        // 물건 둘레 칸 (8, 9, 6, 3, 2, 1, 4, 7 순서: 이웃한 번호끼리 한 걸음)
        static readonly int[] RX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        static readonly int[] RY = { -1, -1, 0, 1, 1, 1, 0, -1 };

        /// <summary>대열 (앞사람 둘레 번호, 짝 둘레 번호). 마주 보기 8가지와 모서리 나란히 8가지.</summary>
        static readonly int[] FormA, FormB;
        static readonly List<int>[] FormTurns;

        const int StepCost = 10, TurnCost = 14, OffFormCost = 2, BusyCellCost = 40, AwayFromTableCost = 40, OffFormStartCost = 30, CrossedStartCost = 300;

        static WorkerSystem()
        {
            var a = new List<int>();
            var b = new List<int>();
            for (int i = 0; i < 8; i++)
                for (int j = 0; j < 8; j++)
                {
                    int gap = (j - i + 8) % 8;
                    if (gap == 4 || (i % 2 == 1 && (gap == 2 || gap == 6))) { a.Add(i); b.Add(j); }
                }
            FormA = a.ToArray();
            FormB = b.ToArray();
            FormTurns = new List<int>[FormA.Length];
            for (int f = 0; f < FormA.Length; f++)
            {
                FormTurns[f] = new List<int>();
                for (int g = 0; g < FormA.Length; g++)
                {
                    int da = (FormA[g] - FormA[f] + 8) % 8, db = (FormB[g] - FormB[f] + 8) % 8;
                    if ((da == 1 || da == 7) && (db == 1 || db == 7)) FormTurns[f].Add(g);
                }
            }
        }

        /// <summary>위·아래(8·2) 대열인지.</summary>
        static bool IsSides(int f) => FormA[f] % 4 == 0 && FormB[f] % 4 == 0;

        /// <summary>마주 본 모서리(7·3, 9·1) 대열인지. 돌려 설 때만 거치고, 처음부터 이렇게 서지는 않는다.</summary>
        static bool IsCrossed(int f) => FormA[f] % 2 == 1 && (FormB[f] - FormA[f] + 8) % 8 == 4;

        static GridPos RingTile(GridPos item, int r) => new GridPos(item.X + RX[r], item.Y + RY[r]);

        int[] _formCost = new int[0];
        int[] _formNext = new int[0];
        bool[] _formDone = new bool[0];
        bool[] _formBusy = new bool[0];
        readonly List<long> _heap = new List<long>();
        readonly List<LiftPose> _liftRoute = new List<LiftPose>();
        int[] _mateDist = new int[0];

        /// <summary>goal까지 가는 비용을 모든 (물건 칸, 대열)에 대해 구한다 (거꾸로 찾기). table이 있으면 그 작업 자리에 서며 끝나는 쪽을 고른다.</summary>
        void SearchForms(GameState s, StepContext ctx, GridPos from, GridPos goal, StationDef table, Worker w, Worker mate)
        {
            var map = ctx.Map;
            int mw = map.Width, cells = map.Width * map.Height, nf = FormA.Length, n = cells * nf;
            if (_formCost.Length < n) { _formCost = new int[n]; _formNext = new int[n]; _formDone = new bool[n]; }
            if (_formBusy.Length < cells) _formBusy = new bool[cells];
            for (int i = 0; i < n; i++) { _formCost[i] = int.MaxValue; _formDone[i] = false; }
            Array.Clear(_formBusy, 0, cells);
            for (int i = 0; i < s.Workers.Count; i++)
            {
                // 서서 일하는 사람이 있는 칸은 되도록 피한다 (쉬는 사람은 비켜 준다)
                var o = s.Workers[i];
                if (o == w || o == mate || o.Path.Count > 0 || o.State == WorkerState.Idle || !map.InBounds(o.Tile.X, o.Tile.Y)) continue;
                _formBusy[o.Tile.Y * mw + o.Tile.X] = true;
            }
            _heap.Clear();
            if (!map.InBounds(goal.X, goal.Y)) return;
            int gc = goal.Y * mw + goal.X;
            for (int f = 0; f < nf; f++)
            {
                var a = RingTile(goal, FormA[f]);
                var b = RingTile(goal, FormB[f]);
                if (!map.IsWalkable(a) || !map.IsWalkable(b)) continue;
                int c = IsSides(f) ? 0 : OffFormCost;
                if (table != null && (!IsOperatorSpot(table, a) || !IsOperatorSpot(table, b))) c += AwayFromTableCost;
                _formCost[gc * nf + f] = c;
                _formNext[gc * nf + f] = -1;
                HeapPush(((long)c << 32) | (uint)(gc * nf + f));
            }
            while (_heap.Count > 0)
            {
                int cur = (int)(HeapPop() & 0xFFFFFFFF);
                if (_formDone[cur]) continue;
                _formDone[cur] = true;
                int cell = cur / nf, f = cur % nf, cx = cell % mw, cy = cell / mw;
                int here = _formCost[cur] + EnterCost(mw, cx, cy, f);
                for (int d = 0; d < 4; d++)
                {
                    int nx = cx + CX[d], ny = cy + CY[d];
                    if (map.InBounds(nx, ny)) Relax(ctx, from, goal, nx, ny, f, cur, here + StepCost, mw, nf);
                }
                foreach (int g in FormTurns[f]) Relax(ctx, from, goal, cx, cy, g, cur, here + TurnCost, mw, nf);
            }
        }

        int EnterCost(int mw, int x, int y, int f)
        {
            int c = IsSides(f) ? 0 : OffFormCost;
            if (_formBusy[y * mw + x] || _formBusy[(y + RY[FormA[f]]) * mw + x + RX[FormA[f]]] || _formBusy[(y + RY[FormB[f]]) * mw + x + RX[FormB[f]]]) c += BusyCellCost;
            return c;
        }

        void Relax(StepContext ctx, GridPos from, GridPos goal, int x, int y, int f, int next, int cost, int mw, int nf)
        {
            int i = (y * mw + x) * nf + f;
            if (_formDone[i] || cost >= _formCost[i]) return;
            var m = new GridPos(x, y);
            // 출발 칸에서는 이미 서 있는 사람 칸이 막힌 칸이어도 된다: 비용만 적고 그 모양을 거쳐 가지는 않는다
            bool people = ctx.Map.IsWalkable(RingTile(m, FormA[f])) && ctx.Map.IsWalkable(RingTile(m, FormB[f]));
            if (!people && !m.Equals(from)) return;
            if (!ItemPasses(ctx, m, from, goal)) return;
            _formCost[i] = cost;
            _formNext[i] = next;
            if (people) HeapPush(((long)cost << 32) | (uint)i);
        }

        /// <summary>둘이 든 물건이 지나가도 되는 칸: 출발·도착 칸, 걸을 수 있는 칸, 내려놓는 자리·포장 완료 대차 자리·출고 칸(들고 넘어간다).</summary>
        static bool ItemPasses(StepContext ctx, GridPos m, GridPos from, GridPos goal)
        {
            if (m.Equals(from) || m.Equals(goal) || ctx.Map.IsWalkable(m)) return true;
            var sp = ctx.Spots.At(m);
            return sp != null && (sp.Kind == SpotKind.Drop || sp.Kind == SpotKind.Outbound || (sp.Kind == SpotKind.StationOut && Logistics.IsCarryFed(ctx, sp.StationIndex)));
        }

        void HeapPush(long v)
        {
            int i = _heap.Count;
            _heap.Add(v);
            for (; i > 0 && _heap[(i - 1) / 2] > v; i = (i - 1) / 2) _heap[i] = _heap[(i - 1) / 2];
            _heap[i] = v;
        }

        long HeapPop()
        {
            long top = _heap[0], v = _heap[_heap.Count - 1];
            _heap.RemoveAt(_heap.Count - 1);
            int n = _heap.Count;
            if (n == 0) return top;
            int i = 0;
            for (int k = 1; k < n; k = 2 * i + 1)
            {
                if (k + 1 < n && _heap[k + 1] < _heap[k]) k++;
                if (_heap[k] >= v) break;
                _heap[i] = _heap[k];
                i = k;
            }
            _heap[i] = v;
            return top;
        }

        /// <summary>둘이 물건을 from에서 goal까지 들고 갈 수 있는지 (어떤 대열로든).</summary>
        bool CanCarry(GameState s, StepContext ctx, GridPos from, GridPos goal)
        {
            SearchForms(s, ctx, from, goal, null, null, null);
            int cell = from.Y * ctx.Map.Width + from.X, nf = FormA.Length;
            for (int f = 0; f < nf; f++)
                if (_formCost[cell * nf + f] != int.MaxValue && ctx.Map.IsWalkable(RingTile(from, FormA[f])) && ctx.Map.IsWalkable(RingTile(from, FormB[f]))) return true;
            return false;
        }

        /// <summary>포장대에 올리는 들기면 그 포장대 (끝날 때 작업 자리에 서는 쪽을 고른다).</summary>
        static StationDef LiftTable(StepContext ctx, HaulTask t)
            => t.LiftStep == HandlingStep.LoadPack ? ctx.Factory.Stations[Logistics.CarryTarget(ctx, t.StationIndex)] : null;

        /// <summary>지금 모양 pose에서 goal까지 갈 모양들을 _liftRoute에 채운다. 갈 수 없으면 false.</summary>
        bool FormationRoute(GameState s, StepContext ctx, Worker w, Worker mate, HaulTask t, LiftPose pose, GridPos goal)
        {
            _liftRoute.Clear();
            if (pose.Item.Equals(goal)) return true;
            int form = -1, nf = FormA.Length, mw = ctx.Map.Width;
            for (int f = 0; f < nf; f++)
                if (RingTile(pose.Item, FormA[f]).Equals(pose.Lead) && RingTile(pose.Item, FormB[f]).Equals(pose.Mate)) form = f;
            if (form < 0) return false;
            SearchForms(s, ctx, pose.Item, goal, LiftTable(ctx, t), w, mate);
            int i = (pose.Item.Y * mw + pose.Item.X) * nf + form;
            if (_formCost[i] == int.MaxValue) return false;
            for (i = _formNext[i]; i >= 0; i = _formNext[i])
            {
                var m = new GridPos(i / nf % mw, i / nf / mw);
                _liftRoute.Add(new LiftPose { Lead = RingTile(m, FormA[i % nf]), Item = m, Mate = RingTile(m, FormB[i % nf]) });
            }
            return true;
        }

        /// <summary>_liftRoute를 앞사람 w의 길로 정한다.</summary>
        void SetLiftRoute(Worker w, HaulTask t, LiftPose pose)
        {
            t.Pose = pose;
            t.HasPose = true;
            t.Poses.Clear();
            t.Poses.AddRange(_liftRoute);
            w.ClearPath();
            for (int i = 0; i < _liftRoute.Count; i++) w.Path.Add(_liftRoute[i].Lead);
            w.TargetSpot = w.Path.Count > 0 ? w.Path[w.Path.Count - 1] : w.Tile;
            w.HasTargetSpot = true;
            UpdateArrivedState(w);
        }

        /// <summary>
        /// 들기를 시작할 때 두 사람이 설 칸을 고른다: (둘이 걸어가는 걸음) + (들고 가는 걸음) + (양옆 8·2가 아니면 조금)이 가장 작은 대열.
        /// fixedFirst면 첫 사람은 지금 칸에 그대로 선다. 설 수 있는 대열이 없으면 false.
        /// </summary>
        bool ChooseForm(GameState s, StepContext ctx, Worker first, Worker mate, HaulTask t, bool fixedFirst, out GridPos mine, out GridPos other)
        {
            mine = other = default;
            var map = ctx.Map;
            int cells = map.Width * map.Height, mw = map.Width, nf = FormA.Length;
            var anchor = LiftAnchor(ctx, t);
            bool hasGoal = LiftTarget(s, ctx, t, out var goal);
            if (hasGoal) SearchForms(s, ctx, anchor, goal, LiftTable(ctx, t), first, mate);
            EnsurePlanDist(map);
            if (_mateDist.Length < cells) _mateDist = new int[cells];
            Logistics.DistanceMap(map, first.Tile, _planDist);
            Logistics.DistanceMap(map, mate.Tile, _mateDist);
            long best = long.MaxValue;
            for (int f = 0; f < nf; f++)
            {
                var a = RingTile(anchor, FormA[f]);
                var b = RingTile(anchor, FormB[f]);
                if (!CanStand(s, map, a, first, mate) || !CanStand(s, map, b, mate, first)) continue;
                if (fixedFirst && !a.Equals(first.Tile)) continue;
                int da = _planDist[a.Y * mw + a.X], db = _mateDist[b.Y * mw + b.X];
                if (da == int.MaxValue || db == int.MaxValue) continue;
                long cost = (long)(da + db) * StepCost + (IsSides(f) ? 0 : OffFormStartCost) + (IsCrossed(f) ? CrossedStartCost : 0);
                if (hasGoal)
                {
                    int carry = _formCost[(anchor.Y * mw + anchor.X) * nf + f];
                    if (carry == int.MaxValue) continue;
                    cost += 3L * carry; // 둘이 함께 느리게 걷는다
                }
                if (cost >= best) continue;
                best = cost;
                mine = a;
                other = b;
            }
            return best != long.MaxValue;
        }

        /// <summary>w가 p 칸에 서서 들 수 있는지: 걸을 수 있고(또는 이미 서 있고), 서서 일하는 다른 사람이 없다.</summary>
        static bool CanStand(GameState s, Path.GridMap map, GridPos p, Worker w, Worker mate)
        {
            if (!map.IsWalkable(p) && !w.Tile.Equals(p)) return false;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != w && o != mate && o.Path.Count == 0 && o.State != WorkerState.Idle && Occupies(o, p)) return false;
            }
            return true;
        }

        // ───────────── 들고 가는 중 ─────────────

        static bool InPose(LiftPose q, GridPos p) => q.Lead.Equals(p) || q.Item.Equals(p) || q.Mate.Equals(p);

        /// <summary>지금 걸음에서 나아간 만큼 (0~1).</summary>
        static double PoseProgress(Worker w) => Math.Min(1, Math.Abs(w.X - w.Task.Pose.Lead.X) + Math.Abs(w.Y - w.Task.Pose.Lead.Y));

        /// <summary>w의 짝이 아닌 직원이 모양 q의 세 칸 중 하나를 차지했으면 그 직원.</summary>
        static Worker PoseBlocker(GameState s, Worker w, LiftPose q)
            => OccupantOf(s, w, q.Lead) ?? OccupantOf(s, w, q.Item) ?? OccupantOf(s, w, q.Mate) ?? (PoseProgress(w) > 1e-9 ? null : LifterAt(s, w, q.Item));

        /// <summary>p 칸의 물건을 막 들려고 서 있는 직원.</summary>
        static Worker LifterAt(GameState s, Worker w, GridPos p)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != w && o.Id != w.Task.PartnerId && o.Task != null && o.Task.Kind == HaulKind.Lift && o.Task.Phase == HaulPhase.LiftWait && o.Task.Pose.Item.Equals(p)) return o;
            }
            return null;
        }

        void MarkPose(Path.GridMap map, LiftPose q, GridPos keep)
        {
            Mark(map, q.Lead, keep);
            Mark(map, q.Item, keep);
            Mark(map, q.Mate, keep);
        }

        /// <summary>p 칸에 (사람은 없고) 둘이 든 물건만 있는지.</summary>
        static bool OnlyItemAt(Worker w, GridPos p)
        {
            var t = w.Task;
            bool moving = PoseProgress(w) > 1e-9 && t.Poses.Count > 0;
            if (t.Pose.Lead.Equals(p) || t.Pose.Mate.Equals(p) || (moving && (t.Poses[0].Lead.Equals(p) || t.Poses[0].Mate.Equals(p)))) return false;
            return t.Pose.Item.Equals(p) || (moving && t.Poses[0].Item.Equals(p));
        }

        /// <summary>다음 모양의 두 사람 칸이 걸을 수 있는지.</summary>
        static bool LiftStepClear(StepContext ctx, Worker w)
        {
            var t = w.Task;
            if (t.Poses.Count == 0 || PoseProgress(w) > 1e-9) return true;
            return ctx.Map.IsWalkable(t.Poses[0].Lead) && ctx.Map.IsWalkable(t.Poses[0].Mate);
        }

        static void PosePoint(Worker w, GridPos from, GridPos to, out double x, out double y)
        {
            double k = w.Task.Poses.Count > 0 ? PoseProgress(w) : 0;
            x = from.X + (to.X - from.X) * k;
            y = from.Y + (to.Y - from.Y) * k;
        }

        static void MatePos(Worker lead, out double x, out double y)
        {
            var t = lead.Task;
            PosePoint(lead, t.Pose.Mate, t.Poses.Count > 0 ? t.Poses[0].Mate : t.Pose.Mate, out x, out y);
        }

        /// <summary>둘이 든 물건의 위치 (타일 좌표). lead는 앞사람.</summary>
        public static void LiftItemPos(Worker lead, out double x, out double y)
        {
            var t = lead.Task;
            PosePoint(lead, t.Pose.Item, t.Poses.Count > 0 ? t.Poses[0].Item : t.Pose.Item, out x, out y);
        }

        /// <summary>
        /// 들고 가는 두 사람이 바라보는 쪽: 나란히 가면 둘 다 가는 쪽, 앞뒤로 가면 앞선 사람은 뒷걸음(가는 쪽의 반대)으로, 뒤따르는 사람은 가는 쪽.
        /// 제자리에서 대열을 돌릴 때는 물건 쪽.
        /// </summary>
        static void FacePair(GameState s, Worker w)
        {
            var t = w.Task;
            var mate = s.Worker(t.PartnerId);
            if (t.Poses.Count == 0 || mate == null) return;
            var q = t.Poses[0];
            int dx = q.Item.X - t.Pose.Item.X, dy = q.Item.Y - t.Pose.Item.Y;
            if (dx == 0 && dy == 0)
            {
                w.FaceX = q.Item.X - q.Lead.X;
                w.FaceY = q.Item.Y - q.Lead.Y;
                mate.FaceX = q.Item.X - q.Mate.X;
                mate.FaceY = q.Item.Y - q.Mate.Y;
                return;
            }
            int lead = (q.Lead.X - q.Mate.X) * dx + (q.Lead.Y - q.Mate.Y) * dy;
            int a = lead > 0 ? -1 : 1, b = lead < 0 ? -1 : 1;
            w.FaceX = dx * a;
            w.FaceY = dy * a;
            mate.FaceX = dx * b;
            mate.FaceY = dy * b;
        }

        /// <summary>대열 정보가 없는 예전 세이브: 위·아래(8·2) 모양으로 채운다.</summary>
        static void RestorePose(Worker w)
        {
            var t = w.Task;
            LiftPose At(GridPos p) => new LiftPose { Lead = p, Item = new GridPos(p.X, p.Y + 1), Mate = new GridPos(p.X, p.Y + 2) };
            var at = w.Tile;
            if (w.Path.Count > 0)
            {
                // 걷는 중이면 떠난 칸에서 시작
                var n = w.Path[0];
                at = new GridPos(n.X - Math.Sign(n.X - w.X), n.Y - Math.Sign(n.Y - w.Y));
            }
            t.Pose = At(at);
            t.Poses.Clear();
            for (int i = 0; i < w.Path.Count; i++) t.Poses.Add(At(w.Path[i]));
            t.HasPose = true;
        }
    }
}

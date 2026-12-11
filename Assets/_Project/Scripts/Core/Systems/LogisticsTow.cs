using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>끌려가는 대차의 칸 차지와 대차 옮기기 지시 규칙 (M1 침대 공장 2차 피드백, SPEC 7.3).</summary>
    public static partial class Logistics
    {
        /// <summary>직원 o가 끄는 대차가 p 칸을 차지하는지: 대차가 있는 칸, 대차가 들어갈 칸(직원 칸), 직원과 대차가 예약한 다음 칸.</summary>
        public static bool TowOccupies(Worker o, GridPos p)
            => o.TowCart >= 0 && (o.TrailFrom.Equals(p) || o.TrailTo.Equals(p) || (o.HasTowNext && (o.TowNext.Equals(p) || o.CartNext.Equals(p))));

        /// <summary>except가 아닌 직원 중 끄는 대차가 p 칸을 차지한 직원. 없으면 null.</summary>
        public static Worker TowerOn(GameState s, Worker except, GridPos p)
        {
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var o = s.Workers[i];
                if (o != except && TowOccupies(o, p)) return o;
            }
            return null;
        }

        /// <summary>둘이 마주 들고 지나는 칸인지 (내려놓는 자리·포장 완료 대차·출고 칸의 위·아래 칸): 대차를 세우지 않는다.</summary>
        public static bool IsLiftLane(StepContext ctx, GridPos p)
        {
            for (int dy = -1; dy <= 1; dy += 2)
            {
                var sp = ctx.Spots.At(new GridPos(p.X, p.Y + dy));
                if (sp == null) continue;
                if (sp.Stock && dy > 0) continue; // 재고 칸 위쪽은 가공 완료 자리 앞이라 대차를 세울 수 있어야 한다 (M2)
                if (sp.Kind == SpotKind.Drop || sp.Kind == SpotKind.Outbound) return true;
                if (sp.Kind == SpotKind.StationOut && IsCarryFed(ctx, sp.StationIndex)) return true;
            }
            return false;
        }

        /// <summary>사람이 일하는 칸(작업자 자리, 하역·출고·상차 칸)이나 둘이 들고 지나는 칸인지: 대차를 세우지 않는다.</summary>
        static bool IsKeepClear(StepContext ctx, GridPos p)
        {
            var f = ctx.Factory;
            return IsOperatorTile(ctx, p) || IsLiftLane(ctx, p) || IsWorkSpot(f.MaterialIn.WorkSpots, p) || IsWorkSpot(f.Outbound.WorkSpots, p)
                || (f.DockOut != null && IsWorkSpot(f.DockOut.WorkSpots, p));
        }

        /// <summary>
        /// 대차를 p 칸에 놓을 수 없는 사유 (대차 옮기기 지시, 화면 미리 보기와 커맨드가 함께 쓴다). 놓을 수 있으면 null.
        /// 기계·작업대·벽, 물건(파렛트·내려놓는 자리·바닥 더미), 다른 대차(또는 그리로 가라는 지시), 작업 자리·들고 지나는 칸, 길을 완전히 막는 칸.
        /// </summary>
        public static string CartTargetIssue(GameState s, StepContext ctx, Cart cart, GridPos p)
        {
            var map = ctx.Map;
            if (!map.IsStaticWalkable(p)) return CartIssue.Blocked;
            var sp = ctx.Spots.At(p);
            if (map.IsObjectBlocked(p) || (sp != null && (!sp.HoldsCart || s.FloorAt(sp.Id) != null))) return CartIssue.Object;
            for (int i = 0; i < s.Carts.Count; i++)
            {
                var c = s.Carts[i];
                if (c == cart) continue;
                var cp = CartPos(ctx, c);
                if (cp.HasValue && cp.Value.Equals(p)) return CartIssue.Cart;
            }
            for (int i = 0; i < s.CartOrders.Count; i++)
                if (s.CartOrders[i].CartId != cart.Id && s.CartOrders[i].Target.Equals(p)) return CartIssue.Cart;
            if (sp == null && IsKeepClear(ctx, p)) return CartIssue.WorkTile;
            var here = CartPos(ctx, cart);
            if (here.HasValue) map.SetCart(here.Value, false);
            bool open = KeyTilesConnected(s, ctx, p);
            if (here.HasValue) map.SetCart(here.Value, true);
            return open ? null : CartIssue.Path;
        }

        /// <summary>
        /// 지금 할 수 있는 대차 옮기기 지시 (여유가 생긴 직원): 대차가 비었고(또는 바닥에 세워 둠) 아무도 쓰지 않고, 목표 칸에 놓을 수 있는 것 중 먼저 들어온 것.
        /// 실은 대차나 작업 중인 스테이션의 완료 대차는 그 일이 끝날 때까지 기다린다. 없으면 null.
        /// </summary>
        public static HaulTask FindCartOrder(GameState s, StepContext ctx)
        {
            for (int i = 0; i < s.CartOrders.Count; i++)
            {
                var o = s.CartOrders[i];
                var c = s.Cart(o.CartId);
                if (c == null) { s.CartOrders.RemoveAt(i--); continue; }
                var here = CartPos(ctx, c);
                if (here.HasValue && here.Value.Equals(o.Target)) { s.CartOrders.RemoveAt(i--); continue; }
                if (!CartIdle(s, ctx, c)) continue;
                var target = ctx.Spots.At(o.Target);
                if (o.Auto ? !ctx.Map.IsWalkable(o.Target) : CartTargetIssue(s, ctx, c, o.Target) != null) continue;
                if (target != null && !SpotFree(s, target.Id)) continue;
                return new HaulTask
                {
                    Kind = HaulKind.MoveCart, CartId = c.Id, SourceSpot = c.Parked ? null : c.SpotId,
                    TargetSpot = target?.Id, ParkPos = o.Target, HasPark = target == null,
                };
            }
            return null;
        }

        /// <summary>대차를 쓰는 일이 없는지: 끌거나 예약한 직원이 없고, 바닥에 세워 두었거나, 자리에 있으면 비었고 그 스테이션이 완료 대차로 쓰는 중이 아니다.</summary>
        static bool CartIdle(GameState s, StepContext ctx, Cart c)
        {
            if (c.HaulerId >= 0 || c.ReservedBy >= 0) return false;
            if (c.Parked) return true;
            if (!c.IsEmpty) return false;
            var sp = ctx.Spots.Get(c.SpotId);
            if (sp == null) return false;
            if (sp.Kind != SpotKind.StationOut) return true;
            return s.Stations[sp.StationIndex].Current < 0 && WorkerSystem.InputCount(s, ctx.Spots, sp.StationIndex) == 0;
        }
    }

    /// <summary>대차를 놓을 수 없는 사유.</summary>
    public static class CartIssue
    {
        /// <summary>기계·작업대·벽·맵 밖.</summary>
        public const string Blocked = "blocked";
        /// <summary>물건이 놓이는 칸.</summary>
        public const string Object = "object";
        /// <summary>다른 대차.</summary>
        public const string Cart = "cart";
        /// <summary>작업 자리나 둘이 들고 지나는 칸.</summary>
        public const string WorkTile = "work";
        /// <summary>길을 완전히 막는 칸.</summary>
        public const string Path = "path";
    }
}

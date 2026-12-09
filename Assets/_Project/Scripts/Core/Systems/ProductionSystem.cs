using System;
using SofaSoGood.Core.Data;
using SofaSoGood.Core.Model;
using SofaSoGood.Core.Sim;

namespace SofaSoGood.Core.Systems
{
    /// <summary>
    /// 스테이션 작업 진행과 아이템 넘기기 (SPEC 7.1, 7.2). 순서: 이동 중 아이템 도착 → 스테이션 진행·완료 →
    /// 출력 버퍼에서 다음 공정·창고로 넘기기 → 자재 더미에서 첫 공정으로 넘기기.
    /// </summary>
    public sealed class ProductionSystem : ISimSystem
    {
        /// <inheritdoc />
        public void Step(GameState s, StepContext ctx)
        {
            ArriveMovingItems(s, ctx);
            for (int i = 0; i < s.Stations.Count; i++) WorkStation(s, ctx, s.Stations[i], ctx.Factory.Stations[i]);
            for (int i = 0; i < s.Stations.Count; i++) HandOffOutput(s, ctx, s.Stations[i]);
            FeedFromMaterialPile(s, ctx);
        }

        static void ArriveMovingItems(GameState s, StepContext ctx)
        {
            for (int i = 0; i < s.Items.Count; i++)
            {
                var it = s.Items[i];
                if (it.State != ItemState.Moving) continue;
                it.TransitRemaining -= ctx.Dt;
                if (it.TransitRemaining > 1e-9) continue;
                it.TransitRemaining = 0;
                it.From = null;
                if (it.Location == LocationIds.Warehouse)
                {
                    s.WarehouseIncoming--;
                    s.Warehouse.Add(it.Id);
                    it.State = ItemState.Stored;
                }
                else
                {
                    var st = s.Station(it.Location);
                    st.Incoming--;
                    st.Input.Add(it.Id);
                    it.State = ItemState.Queued;
                }
            }
        }

        static void WorkStation(GameState s, StepContext ctx, StationState st, StationDef def)
        {
            if (st.Current < 0 && st.Input.Count > 0)
            {
                int pick = PickNext(s, st);
                int id = st.Input[pick];
                st.Input.RemoveAt(pick);
                st.Current = id;
                st.Progress = 0;
                s.Item(id).State = ItemState.InProcess;
            }
            if (st.Current < 0) return;

            var item = s.Item(st.Current);
            if (st.Progress < 1)
            {
                var step = ctx.Data.Product(item.ProductId).Route[item.StepIndex];
                st.Progress = Math.Min(1, st.Progress + ProgressPerStep(s, ctx, st, step));
            }
            if (st.Progress >= 1 && st.Output.Count < def.OutputCap)
            {
                item.StepIndex++;
                item.State = ItemState.Done;
                st.Output.Add(item.Id);
                st.Current = -1;
                st.Progress = 0;
                ctx.Events.Emit(new ItemProcessed(st.Id, item.Id));
            }
        }

        /// <summary>입력 버퍼에서 다음에 처리할 아이템의 인덱스: 픽업일이 빠른 것, 같으면 ID가 작은 것.</summary>
        public static int PickNext(GameState s, StationState st)
        {
            int best = 0;
            var bi = s.Item(st.Input[0]);
            for (int i = 1; i < st.Input.Count; i++)
            {
                var it = s.Item(st.Input[i]);
                if (it.PickupDay < bi.PickupDay || (it.PickupDay == bi.PickupDay && it.Id < bi.Id))
                {
                    best = i;
                    bi = it;
                }
            }
            return best;
        }

        /// <summary>이번 스텝의 진행량 (SPEC 7.2). 작업 중인 직원이 없거나 기계 공정이 고장이면 0.</summary>
        public static double ProgressPerStep(GameState s, StepContext ctx, StationState st, RouteStepDef step)
        {
            if (st.Broken && ctx.Data.Process(st.Process).HasMachine) return 0;
            int present = 0, craftSum = 0;
            for (int i = 0; i < s.Workers.Count; i++)
            {
                var w = s.Workers[i];
                if (!w.IsWorkingAt(st.Id)) continue;
                present++;
                craftSum += w.Craft;
            }
            if (present == 0) return 0;
            double rate = SpeedFactor(present, step.RequiredWorkers, (double)craftSum / present, ctx.Data.Balance, ctx.Data.Workers);
            return ctx.Dt * rate / step.BaseTime;
        }

        /// <summary>
        /// 작업 속도 배율 = staffFactor × skill (SPEC 7.2).
        /// 인원 부족: 1 / understaffMultiplier^(required − present), 초과: 1 + overstaffBonusPerWorker × (present − required).
        /// skill = skillFactorMin + 평균 craft / 100 × skillFactorRange.
        /// </summary>
        public static double SpeedFactor(int present, int required, double avgCraft, BalanceDef b, WorkersDef w)
        {
            if (present <= 0) return 0;
            double staff = present < required
                ? 1.0 / Math.Pow(b.UnderstaffMultiplier, required - present)
                : 1.0 + b.OverstaffBonusPerWorker * (present - required);
            double skill = w.SkillFactorMin + avgCraft / 100.0 * w.SkillFactorRange;
            return staff * skill;
        }

        static void HandOffOutput(GameState s, StepContext ctx, StationState st)
        {
            if (st.Output.Count == 0) return;
            var item = s.Item(st.Output[0]);
            var route = ctx.Data.Product(item.ProductId).Route;
            if (item.StepIndex >= route.Length)
            {
                if (s.Warehouse.Count + s.WarehouseIncoming >= ctx.Factory.Warehouse.Capacity) return;
                st.Output.RemoveAt(0);
                s.WarehouseIncoming++;
                StartMove(item, st.Id, LocationIds.Warehouse, ctx);
                return;
            }
            int target = FindInputStation(s, ctx, route[item.StepIndex].Process);
            if (target < 0) return;
            st.Output.RemoveAt(0);
            var dst = s.Stations[target];
            dst.Incoming++;
            StartMove(item, st.Id, dst.Id, ctx);
        }

        static void FeedFromMaterialPile(GameState s, StepContext ctx)
        {
            // 첫 공정에 자리가 있는 자재 중 픽업일이 가장 빠른 것 하나를 넘긴다
            int bestIdx = -1, bestStation = -1;
            Item best = null;
            for (int i = 0; i < s.MaterialPile.Count; i++)
            {
                var it = s.Item(s.MaterialPile[i]);
                int target = FindInputStation(s, ctx, ctx.Data.Product(it.ProductId).Route[0].Process);
                if (target < 0) continue;
                if (best == null || it.PickupDay < best.PickupDay || (it.PickupDay == best.PickupDay && it.Id < best.Id))
                {
                    best = it;
                    bestIdx = i;
                    bestStation = target;
                }
            }
            if (best == null) return;
            s.MaterialPile.RemoveAt(bestIdx);
            var dst = s.Stations[bestStation];
            dst.Incoming++;
            StartMove(best, LocationIds.MaterialIn, dst.Id, ctx);
        }

        /// <summary>공정을 맡는 스테이션 중 입력 버퍼(이동 중 포함)에 자리가 가장 많은 곳. 없으면 -1.</summary>
        static int FindInputStation(GameState s, StepContext ctx, string process)
        {
            int best = -1, bestFree = 0;
            for (int i = 0; i < s.Stations.Count; i++)
            {
                var st = s.Stations[i];
                if (st.Process != process) continue;
                int free = ctx.Factory.Stations[i].InputCap - st.Input.Count - st.Incoming;
                if (free > bestFree)
                {
                    best = i;
                    bestFree = free;
                }
            }
            return best;
        }

        static void StartMove(Item item, string from, string to, StepContext ctx)
        {
            item.State = ItemState.Moving;
            item.From = from;
            item.Location = to;
            item.TransitRemaining = ctx.Data.Balance.HandoffSeconds;
        }
    }
}

using System;
using System.Collections.Generic;

namespace SofaSoGood.Core.Data
{
    /// <summary>config.json — 시간, 시작 조건, 전역 설정.</summary>
    [Serializable]
    public sealed class ConfigDef
    {
        public double SecondsPerDay;
        public int DaysPerWeek;
        public int WeeksPerMonth;
        public int MonthsPerYear;
        public double SimStep;
        public int MaxStepsPerFrame;
        public double[] Speeds;
        public int DefaultSpeedIndex;
        public double DebugSpeed;
        public int EndingYear;
        public int StartCash;
        public string StartFactory;
        public int StartWorkers;

        /// <summary>시작 직원의 담당 (스테이션 ID 또는 "warehouse"). 개수가 모자라면 나머지는 담당 없음.</summary>
        public string[] StartAssignments;
        public Dictionary<string, int> RentPerMonth;
        public int BankruptcyMonths;
        public string CurrencySymbolKey;
        public ulong RngSeed;
    }

    /// <summary>processes.json의 공정 하나.</summary>
    [Serializable]
    public sealed class ProcessDef
    {
        public string Id;
        public string NameKey;
        public bool HasMachine;

        /// <summary>이 공정을 마친 아이템의 단계 이름 (스프라이트 ID item_{productId}_{doneStage}).</summary>
        public string DoneStage;
    }

    /// <summary>제품 경로의 한 단계.</summary>
    [Serializable]
    public sealed class RouteStepDef
    {
        public string Process;
        public double BaseTime;
        public int RequiredWorkers;
    }

    /// <summary>products.json의 제품 하나.</summary>
    [Serializable]
    public sealed class ProductDef
    {
        public string Id;
        public string NameKey;
        public string Size;
        public RouteStepDef[] Route;
        public IntRange SubcontractFee;
    }

    /// <summary>자재 반입구.</summary>
    [Serializable]
    public sealed class MaterialInDef
    {
        public GridPos Pos;
        public int Capacity;
        public GridPos TruckPos;
        public GridPos[] WorkSpots;
    }

    /// <summary>창고.</summary>
    [Serializable]
    public sealed class WarehouseDef
    {
        public GridPos Pos;
        public GridPos Footprint;
        public int Capacity;
        public GridPos[] WorkSpots;
    }

    /// <summary>출하 도크.</summary>
    [Serializable]
    public sealed class DockOutDef
    {
        public GridPos TruckPos;
        public GridPos[] WorkSpots;
    }

    /// <summary>공장 안의 스테이션 배치.</summary>
    [Serializable]
    public sealed class StationDef
    {
        public string Id;
        public string Process;
        public GridPos Pos;
        public GridPos Footprint;
        public int Slots;
        public int InputCap;
        public int OutputCap;
        public GridPos[] WorkSpots;
    }

    /// <summary>factories.json의 공장 하나.</summary>
    [Serializable]
    public sealed class FactoryDef
    {
        public string Id;
        public string NameKey;
        public int GridW;
        public int GridH;
        public int WorkerCap;
        public int MaxActiveOrders;
        public MaterialInDef MaterialIn;
        public WarehouseDef Warehouse;
        public DockOutDef DockOut;
        public StationDef[] Stations;
        public GridPos[] Walls;
    }

    /// <summary>workers.json — 직원 생성·급여·이동 계수.</summary>
    [Serializable]
    public sealed class WorkersDef
    {
        public int StatMin;
        public int StatMax;
        public int SalaryBase;
        public int SalaryPerStatPoint;
        public double SeveranceMonths;
        public int CandidatesPerMonth;
        public double WalkSpeedBase;
        public double WalkSpeedPerStamina;
        public double SkillFactorMin;
        public double SkillFactorRange;
        public int HelpThreshold;
        public int ReturnThreshold;

        /// <summary>직원 판단 주기(초).</summary>
        public double DecisionInterval;
        public string NamePoolKey;
    }

    /// <summary>clients.json의 거래처 하나.</summary>
    [Serializable]
    public sealed class ClientDef
    {
        public string Id;
        public string NameKey;
        public Dictionary<string, int> Products;
        public IntRange Qty;
        public IntRange LeadDays;
        public double FeeMultiplier;
    }

    /// <summary>offers.json — 주문 제안 규칙.</summary>
    [Serializable]
    public sealed class OffersDef
    {
        public double MeanDaysBetweenOffers;
        public double OfferExpireDays;
        public int MaxOpenOffers;
        public double MaterialTruckDelayDays;
    }

    /// <summary>events.json의 고장 규칙.</summary>
    [Serializable]
    public sealed class BreakdownDef
    {
        public double DailyChancePerMachine;
        public int RepairCost;
        public double TechArrivalDays;
        public double RepairDays;
    }

    /// <summary>events.json의 지연 규칙.</summary>
    [Serializable]
    public sealed class LateDef
    {
        public double PenaltyPerDay;
        public double MaxPenalty;
        public double RetryTruckEveryDays;
    }

    /// <summary>events.json의 트럭 규칙.</summary>
    [Serializable]
    public sealed class TruckDef
    {
        public double PickupWaitDays;
        public double LoadSecondsPerUnit;
        public double UnloadSecondsPerUnit;
    }

    /// <summary>events.json.</summary>
    [Serializable]
    public sealed class EventsDef
    {
        public BreakdownDef Breakdown;
        public LateDef Late;
        public TruckDef Truck;
    }

    /// <summary>balance.json — 비율·공식 계수.</summary>
    [Serializable]
    public sealed class BalanceDef
    {
        public double UnderstaffMultiplier;
        public double OverstaffBonusPerWorker;
        public double HandoffSeconds;
    }
}

using System;
using SofaSoGood.Core.Data;

namespace SofaSoGood.Core.Model
{
    /// <summary>대차 옮기기 지시 (플레이어가 대차와 바닥 칸을 클릭). 여유가 생긴 직원이 한다.</summary>
    [Serializable]
    public sealed class CartOrder
    {
        /// <summary>옮길 대차 ID.</summary>
        public int CartId;

        /// <summary>목표 칸.</summary>
        public GridPos Target;

        /// <summary>플레이어 지시가 아니라, 길을 열려고 치운 대차를 원래 자리로 되돌리는 지시인지.</summary>
        public bool Auto;
    }

    /// <summary>막는 대차 치우기의 단계.</summary>
    public enum ClearPhase
    {
        /// <summary>막는 대차로 걸어간다 (끌던 대차는 제자리에 세워 두었다).</summary>
        WalkToBlocker,
        /// <summary>막는 대차에 붙는 중.</summary>
        AttachBlocker,
        /// <summary>막는 대차를 빈 칸으로 끌고 간다.</summary>
        HaulAway,
        /// <summary>끌던 대차로 돌아간다.</summary>
        WalkToOwn,
        /// <summary>끌던 대차에 다시 붙는 중.</summary>
        AttachOwn,
        /// <summary>열린 길을 끌던 대차와 함께 지나간다.</summary>
        Pass,
        /// <summary>치워 둔 대차로 되돌아간다.</summary>
        WalkBack,
        /// <summary>치워 둔 대차에 붙는 중.</summary>
        AttachBack,
        /// <summary>치워 둔 대차를 원래 자리로 되돌린다.</summary>
        HaulHome,
        /// <summary>끌던 대차로 다시 간다 (되돌려 놓은 뒤).</summary>
        ReturnToOwn,
        /// <summary>끌던 대차에 다시 붙는 중 (마지막).</summary>
        ReattachOwn,
    }

    /// <summary>길을 막는 대차를 치우고 지나간 뒤 원래 자리로 되돌려 놓는 일. 끝나면 하던 일을 이어 간다.</summary>
    [Serializable]
    public sealed class ClearJob
    {
        /// <summary>예약에 쓰는 일 번호.</summary>
        public int Id;

        /// <summary>단계.</summary>
        public ClearPhase Phase;

        /// <summary>치울 대차.</summary>
        public int CartId;

        /// <summary>치울 대차가 원래 있던 자리 ID. 바닥 칸이면 null.</summary>
        public string HomeSpot;

        /// <summary>원래 있던 칸.</summary>
        public GridPos Home;

        /// <summary>치워 둘 칸.</summary>
        public GridPos Dest;

        /// <summary>막는 대차 바로 앞에서 설 칸.</summary>
        public GridPos Near;

        /// <summary>막는 대차를 지난 첫 칸 (되돌려 놓은 뒤 설 칸).</summary>
        public GridPos Far;

        /// <summary>끌던 대차와 함께 지나갈 때 직원이 설 칸.</summary>
        public GridPos PassTile;

        /// <summary>지나간 뒤 바로 되돌려 놓는지. 아니면 되돌리기 지시(CartOrder)를 남긴다.</summary>
        public bool Restore;

        /// <summary>끌던 대차. 없으면 -1.</summary>
        public int OwnCart = -1;

        /// <summary>끌던 대차를 세워 둔 칸.</summary>
        public GridPos OwnTile;

        /// <summary>지금 끌고 있는 대차. 없으면 -1.</summary>
        public int Attached = -1;

        /// <summary>현재 단계의 남은 시간(초).</summary>
        public double Remaining;

        /// <summary>나아가지 못한 시간(초).</summary>
        public double Stuck;

        /// <summary>치우기 전에 가던 칸.</summary>
        public GridPos SavedTarget;

        /// <summary>SavedTarget이 유효한지.</summary>
        public bool SavedHasTarget;

        /// <summary>치우기 전에 대차를 넣으러 가던 칸.</summary>
        public GridPos SavedHaulDest;

        /// <summary>SavedHaulDest가 유효한지.</summary>
        public bool SavedHasHaulDest;

        /// <summary>제자리에 되돌리지 못해 다른 빈 칸에 세우기로 했는지 (M2).</summary>
        public bool Rescued;
    }
}

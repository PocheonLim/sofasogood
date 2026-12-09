using System;
using System.Collections.Generic;

namespace SofaSoGood.Core.Model
{
    /// <summary>스테이션의 실행 상태. 배치는 FactoryDef.Stations에 있고 여기는 버퍼·진행만 가진다.</summary>
    [Serializable]
    public sealed class StationState
    {
        /// <summary>스테이션 ID (factories.json).</summary>
        public string Id;

        /// <summary>공정 ID.</summary>
        public string Process;

        /// <summary>입력 버퍼의 아이템 ID (도착 순).</summary>
        public List<int> Input = new List<int>();

        /// <summary>입력 버퍼로 이동 중인 아이템 수 (자리를 미리 잡아 둔다).</summary>
        public int Incoming;

        /// <summary>처리 중인 아이템 ID. 없으면 -1.</summary>
        public int Current = -1;

        /// <summary>처리 진행도 0~1. 1이면 완료했지만 출력 버퍼가 가득 차 기다리는 중.</summary>
        public double Progress;

        /// <summary>출력 버퍼의 아이템 ID.</summary>
        public List<int> Output = new List<int>();

        /// <summary>고장 여부 (hasMachine 공정만, M1.8).</summary>
        public bool Broken;

        /// <summary>이번 스텝에 작업 중인 직원 수 (WorkerSystem 결과로 매 스텝 다시 센다. 저장하지 않아도 된다).</summary>
        public int Present;

        /// <summary>일감 수 = 입력 버퍼 + 처리 중 아이템.</summary>
        public int WorkCount => Input.Count + (Current >= 0 ? 1 : 0);
    }
}

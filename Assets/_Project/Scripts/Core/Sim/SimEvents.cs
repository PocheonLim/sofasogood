using System.Collections.Generic;
using SofaSoGood.Core.Model;

namespace SofaSoGood.Core.Sim
{
    /// <summary>View·UI 알림용 이벤트의 기반 클래스.</summary>
    public abstract class SimEvent
    {
    }

    /// <summary>배속이 바뀌었음.</summary>
    public sealed class SpeedChanged : SimEvent
    {
        /// <summary>새 배속 인덱스.</summary>
        public readonly int SpeedIndex;

        /// <summary>새 배속 인덱스로 만든다.</summary>
        public SpeedChanged(int speedIndex) { SpeedIndex = speedIndex; }
    }

    /// <summary>새 날이 시작됨.</summary>
    public sealed class DayStarted : SimEvent
    {
        /// <summary>시작된 날.</summary>
        public readonly CalendarDate Date;

        /// <summary>날짜로 만든다.</summary>
        public DayStarted(CalendarDate date) { Date = date; }
    }

    /// <summary>스테이션이 아이템 하나의 공정을 마쳤음 (머리 위 "+1" 연출).</summary>
    public sealed class ItemProcessed : SimEvent
    {
        /// <summary>스테이션 ID.</summary>
        public readonly string StationId;

        /// <summary>아이템 ID.</summary>
        public readonly int ItemId;

        /// <summary>스테이션과 아이템으로 만든다.</summary>
        public ItemProcessed(string stationId, int itemId) { StationId = stationId; ItemId = itemId; }
    }

    /// <summary>시스템이 이벤트를 내보내는 곳.</summary>
    public interface IEventSink
    {
        /// <summary>이벤트를 하나 내보낸다.</summary>
        void Emit(SimEvent e);
    }

    /// <summary>스텝 동안 쌓인 이벤트를 모아 두었다가 View가 꺼내 간다.</summary>
    public sealed class EventQueue : IEventSink
    {
        readonly List<SimEvent> _events = new List<SimEvent>(64);

        /// <summary>쌓인 이벤트 수.</summary>
        public int Count => _events.Count;

        /// <inheritdoc />
        public void Emit(SimEvent e) => _events.Add(e);

        /// <summary>쌓인 이벤트를 into에 옮기고 비운다.</summary>
        public void DrainTo(List<SimEvent> into)
        {
            into.AddRange(_events);
            _events.Clear();
        }
    }
}

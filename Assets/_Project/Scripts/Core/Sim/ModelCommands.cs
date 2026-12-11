using System;
using SofaSoGood.Core.Systems;

namespace SofaSoGood.Core.Sim
{
    /// <summary>자사 모델을 출시한다 (단종 예정이면 취소, M2).</summary>
    public sealed class LaunchModelCommand : ICommand
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>모델 ID로 만든다.</summary>
        public LaunchModelCommand(string modelId) { ModelId = modelId; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var m = Stock.Model(s, ModelId);
            if (s.OwnModelsOpen && m != null) RetailSystem.Launch(s, ctx.Data, m);
        }
    }

    /// <summary>모델을 단종한다: 남은 재고를 다 팔면 슬롯이 빈다 (M2).</summary>
    public sealed class RetireModelCommand : ICommand
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>모델 ID로 만든다.</summary>
        public RetireModelCommand(string modelId) { ModelId = modelId; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var m = Stock.Model(s, ModelId);
            if (m != null && m.Slot >= 0) m.Retiring = true;
        }
    }

    /// <summary>목표 재고를 정한다. 음수면 자동 추천으로 돌아간다 (M2).</summary>
    public sealed class SetTargetStockCommand : ICommand
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>목표 재고 (음수 = 자동).</summary>
        public readonly int Target;

        /// <summary>모델과 값으로 만든다.</summary>
        public SetTargetStockCommand(string modelId, int target) { ModelId = modelId; Target = target; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var m = Stock.Model(s, ModelId);
            if (m != null) m.ManualTarget = Target < 0 ? -1 : Math.Min(Target, ctx.Data.Business.Stock.MaxPerModel);
        }
    }
}

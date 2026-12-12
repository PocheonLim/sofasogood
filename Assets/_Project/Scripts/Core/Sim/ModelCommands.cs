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
            if (m != null) RetailSystem.Launch(s, ctx.Data, m);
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

    /// <summary>모델의 기본 보유량을 정한다 (0 ~ maxPerModel, M2R).</summary>
    public sealed class SetBaseStockCommand : ICommand
    {
        /// <summary>모델 ID.</summary>
        public readonly string ModelId;

        /// <summary>기본 보유량.</summary>
        public readonly int Count;

        /// <summary>모델과 값으로 만든다.</summary>
        public SetBaseStockCommand(string modelId, int count) { ModelId = modelId; Count = count; }

        /// <inheritdoc />
        public void Execute(GameState s, StepContext ctx)
        {
            var m = Stock.Model(s, ModelId);
            if (m != null) m.BaseStock = Math.Max(0, Math.Min(Count, ctx.Data.Business.Stock.MaxPerModel));
        }
    }
}

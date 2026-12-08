namespace SofaSoGood.Core.Sim
{
    /// <summary>실제 경과 시간을 고정 스텝 횟수로 바꾼다. 한 프레임 최대 스텝을 넘는 시간은 버린다.</summary>
    public sealed class FixedStepRunner
    {
        /// <summary>고정 스텝 길이(초).</summary>
        public double StepSeconds { get; }

        /// <summary>한 프레임에 돌릴 수 있는 최대 스텝 수.</summary>
        public int MaxStepsPerFrame { get; }

        /// <summary>아직 소비하지 않은 시간(초).</summary>
        public double Accumulator { get; private set; }

        /// <summary>마지막 Consume에서 버린 시간(초).</summary>
        public double DroppedSeconds { get; private set; }

        /// <summary>스텝 길이와 프레임당 최대 스텝 수로 만든다.</summary>
        public FixedStepRunner(double stepSeconds, int maxStepsPerFrame)
        {
            StepSeconds = stepSeconds;
            MaxStepsPerFrame = maxStepsPerFrame;
        }

        /// <summary>경과 시간 × 배속을 쌓고, 이번 프레임에 돌릴 스텝 수를 돌려준다.</summary>
        public int Consume(double unscaledDelta, double speed)
        {
            DroppedSeconds = 0;
            if (speed <= 0 || unscaledDelta <= 0) return 0;
            Accumulator += unscaledDelta * speed;
            int steps = 0;
            while (Accumulator >= StepSeconds && steps < MaxStepsPerFrame)
            {
                Accumulator -= StepSeconds;
                steps++;
            }
            if (Accumulator >= StepSeconds)
            {
                // 최대 스텝을 넘긴 몫은 버린다 (나머지 한 스텝 미만만 남긴다)
                double keep = Accumulator % StepSeconds;
                DroppedSeconds = Accumulator - keep;
                Accumulator = keep;
            }
            return steps;
        }

        /// <summary>보간 비율 (0~1): 직전 스텝과 다음 스텝 사이 위치.</summary>
        public double Alpha => StepSeconds > 0 ? Accumulator / StepSeconds : 0;

        /// <summary>쌓인 시간을 비운다.</summary>
        public void Reset()
        {
            Accumulator = 0;
            DroppedSeconds = 0;
        }
    }
}

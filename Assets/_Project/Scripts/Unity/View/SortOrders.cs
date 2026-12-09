namespace SofaSoGood.Unity.View
{
    /// <summary>SpriteRenderer sortingOrder 기준값. 같은 order 안에서는 Custom Axis(0,1,0)로 정렬된다.</summary>
    public static class SortOrders
    {
        /// <summary>바닥 타일.</summary>
        public const int Floor = -1000;

        /// <summary>바닥 위 오브젝트 (스테이션·직원·아이템).</summary>
        public const int Objects = 0;

        /// <summary>오브젝트 위에 항상 보이는 표시 (진행 바, 선택 표시).</summary>
        public const int Overlay = 500;
    }
}

namespace SofaSoGood.Core.Data
{
    /// <summary>데이터 파일 원문을 읽는 곳. Unity 쪽은 StreamingAssets, 테스트는 메모리.</summary>
    public interface IDataSource
    {
        /// <summary>파일 이름(예: "config.json")으로 원문을 읽는다. 없으면 false.</summary>
        bool TryReadText(string fileName, out string text);
    }
}

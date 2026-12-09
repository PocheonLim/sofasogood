namespace SofaSoGood.Core.Data
{
    /// <summary>데이터 로드·검증 오류 하나. Code는 Localization 키(UI 테이블)이고 나머지는 그 인자다.</summary>
    public sealed class DataError
    {
        /// <summary>Localization 키 (예: data.error.duplicate_id).</summary>
        public readonly string Code;

        /// <summary>문제가 있는 파일.</summary>
        public readonly string File;

        /// <summary>문제가 있는 위치나 ID (예: products[nightstand].route[0]).</summary>
        public readonly string Where;

        /// <summary>추가 정보 (파싱 메시지, 잘못된 값 등).</summary>
        public readonly string Detail;

        /// <summary>오류를 만든다.</summary>
        public DataError(string code, string file, string where = "", string detail = "")
        {
            Code = code;
            File = file;
            Where = where ?? "";
            Detail = detail ?? "";
        }

        /// <inheritdoc />
        public override string ToString() => $"{Code} {File} {Where} {Detail}".Trim();
    }

    /// <summary>DataError 코드 상수. 값은 Localization 키다.</summary>
    public static class DataErrorCodes
    {
        public const string MissingFile = "data.error.missing_file";
        public const string Parse = "data.error.parse";
        public const string Empty = "data.error.empty";
        public const string DuplicateId = "data.error.duplicate_id";
        public const string MissingId = "data.error.missing_id";
        public const string UnknownRef = "data.error.unknown_ref";
        public const string OutOfRange = "data.error.out_of_range";
        public const string BadRange = "data.error.bad_range";
        public const string OutOfGrid = "data.error.out_of_grid";
        public const string Overlap = "data.error.overlap";
        public const string Unsupported = "data.error.unsupported";

        /// <summary>걸어서 갈 수 없는 칸.</summary>
        public const string Unreachable = "data.error.unreachable";
    }
}

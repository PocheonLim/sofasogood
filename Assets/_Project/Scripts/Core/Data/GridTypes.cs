using System;
using Newtonsoft.Json;

namespace SofaSoGood.Core.Data
{
    /// <summary>타일 좌표. JSON에서는 [gx, gy] 배열.</summary>
    [JsonConverter(typeof(GridPosConverter))]
    public struct GridPos : IEquatable<GridPos>
    {
        /// <summary>가로 타일 좌표.</summary>
        public int X;

        /// <summary>세로 타일 좌표.</summary>
        public int Y;

        /// <summary>좌표로 만든다.</summary>
        public GridPos(int x, int y) { X = x; Y = y; }

        /// <inheritdoc />
        public bool Equals(GridPos o) => X == o.X && Y == o.Y;

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is GridPos o && Equals(o);

        /// <inheritdoc />
        public override int GetHashCode() => (X * 397) ^ Y;

        /// <inheritdoc />
        public override string ToString() => $"[{X}, {Y}]";
    }

    /// <summary>[min, max] 정수 범위. JSON에서는 [min, max] 배열.</summary>
    [JsonConverter(typeof(IntRangeConverter))]
    public struct IntRange
    {
        /// <summary>최솟값.</summary>
        public int Min;

        /// <summary>최댓값 (포함).</summary>
        public int Max;

        /// <summary>범위로 만든다.</summary>
        public IntRange(int min, int max) { Min = min; Max = max; }

        /// <inheritdoc />
        public override string ToString() => $"[{Min}, {Max}]";
    }

    /// <summary>[a, b] 배열 ↔ 두 정수 변환의 공통 부분.</summary>
    public static class IntPairJson
    {
        /// <summary>정수 2개 배열을 읽는다.</summary>
        public static (int, int) Read(JsonReader reader)
        {
            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonSerializationException("expected [a, b] array");
            int a = ReadInt(reader);
            int b = ReadInt(reader);
            if (!reader.Read() || reader.TokenType != JsonToken.EndArray)
                throw new JsonSerializationException("expected exactly 2 numbers");
            return (a, b);
        }

        static int ReadInt(JsonReader reader)
        {
            if (!reader.Read() || (reader.TokenType != JsonToken.Integer && reader.TokenType != JsonToken.Float))
                throw new JsonSerializationException("expected number");
            return Convert.ToInt32(reader.Value);
        }

        /// <summary>정수 2개 배열을 쓴다.</summary>
        public static void Write(JsonWriter writer, int a, int b)
        {
            writer.WriteStartArray();
            writer.WriteValue(a);
            writer.WriteValue(b);
            writer.WriteEndArray();
        }
    }

    /// <summary>GridPos JSON 변환기.</summary>
    public sealed class GridPosConverter : JsonConverter<GridPos>
    {
        /// <inheritdoc />
        public override GridPos ReadJson(JsonReader reader, Type objectType, GridPos existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            var (a, b) = IntPairJson.Read(reader);
            return new GridPos(a, b);
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, GridPos value, JsonSerializer serializer) => IntPairJson.Write(writer, value.X, value.Y);
    }

    /// <summary>없을 수도 있는 GridPos 필드용 변환기 (필드에 직접 붙인다).</summary>
    public sealed class NullableGridPosConverter : JsonConverter<GridPos?>
    {
        /// <inheritdoc />
        public override GridPos? ReadJson(JsonReader reader, Type objectType, GridPos? existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            var (a, b) = IntPairJson.Read(reader);
            return new GridPos(a, b);
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, GridPos? value, JsonSerializer serializer)
        {
            if (value.HasValue) IntPairJson.Write(writer, value.Value.X, value.Value.Y);
            else writer.WriteNull();
        }
    }

    /// <summary>IntRange JSON 변환기.</summary>
    public sealed class IntRangeConverter : JsonConverter<IntRange>
    {
        /// <inheritdoc />
        public override IntRange ReadJson(JsonReader reader, Type objectType, IntRange existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            var (a, b) = IntPairJson.Read(reader);
            return new IntRange(a, b);
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, IntRange value, JsonSerializer serializer) => IntPairJson.Write(writer, value.Min, value.Max);
    }
}

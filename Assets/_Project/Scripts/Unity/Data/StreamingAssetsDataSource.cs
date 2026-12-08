using System.IO;
using SofaSoGood.Core.Data;
using UnityEngine;

namespace SofaSoGood.Unity.Data
{
    /// <summary>StreamingAssets/Data 폴더에서 JSON을 읽는다 (Windows·macOS용 파일 접근).</summary>
    public sealed class StreamingAssetsDataSource : IDataSource
    {
        readonly string _root;

        /// <summary>기본 경로(StreamingAssets/Data) 또는 지정 폴더에서 읽는다.</summary>
        public StreamingAssetsDataSource(string root = null)
        {
            _root = root ?? DefaultRoot;
        }

        /// <summary>StreamingAssets/Data 절대 경로.</summary>
        public static string DefaultRoot => Path.Combine(Application.streamingAssetsPath, "Data");

        /// <inheritdoc />
        public bool TryReadText(string fileName, out string text)
        {
            string path = Path.Combine(_root, fileName);
            if (!File.Exists(path))
            {
                text = null;
                return false;
            }
            text = File.ReadAllText(path);
            return true;
        }
    }

    /// <summary>다른 소스를 감싸고 일부 파일 내용을 바꿔치기한다 (캡처 시나리오·테스트용).</summary>
    public sealed class OverrideDataSource : IDataSource
    {
        readonly IDataSource _inner;
        readonly System.Collections.Generic.Dictionary<string, string> _overrides = new System.Collections.Generic.Dictionary<string, string>();

        /// <summary>감쌀 소스로 만든다.</summary>
        public OverrideDataSource(IDataSource inner) { _inner = inner; }

        /// <summary>파일 내용을 바꾼다. null이면 파일이 없는 것으로 취급한다.</summary>
        public OverrideDataSource Set(string fileName, string text)
        {
            _overrides[fileName] = text;
            return this;
        }

        /// <inheritdoc />
        public bool TryReadText(string fileName, out string text)
        {
            if (_overrides.TryGetValue(fileName, out text)) return text != null;
            return _inner.TryReadText(fileName, out text);
        }
    }
}

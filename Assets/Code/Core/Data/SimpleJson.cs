using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AiRougue.Core.Data
{
    /// <summary>
    /// 轻量级递归下降 JSON 解析器，零 UnityEngine 依赖。
    /// 对象解析为 Dictionary&lt;string, object&gt;，数组解析为 List&lt;object&gt;，数字解析为 double。
    /// </summary>
    public static class SimpleJson
    {
        private const int MaxDepth = 128;

        public static object Parse(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException("json");
            }

            JsonParser parser = new JsonParser(json);
            parser.SkipWhitespace();
            if (parser.IsAtEnd)
            {
                throw parser.CreateError("输入为空");
            }

            object value = parser.ParseValue(0);
            parser.SkipWhitespace();
            if (!parser.IsAtEnd)
            {
                throw parser.CreateError("JSON 末尾存在多余字符");
            }

            return value;
        }

        private sealed class JsonParser
        {
            private readonly string _json;
            private int _index;
            private int _line = 1;
            private int _column = 1;

            public JsonParser(string json)
            {
                _json = json;
            }

            public bool IsAtEnd
            {
                get { return _index >= _json.Length; }
            }

            public void SkipWhitespace()
            {
                while (_index < _json.Length)
                {
                    char c = _json[_index];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        Advance();
                    }
                    else
                    {
                        break;
                    }
                }
            }

            public FormatException CreateError(string message)
            {
                return new FormatException(string.Format(
                    CultureInfo.InvariantCulture,
                    "JSON 解析失败（行 {0}，列 {1}，位置 {2}）：{3}",
                    _line,
                    _column,
                    _index,
                    message));
            }

            public object ParseValue(int depth)
            {
                if (depth > MaxDepth)
                {
                    throw CreateError("嵌套层级超过上限 " + MaxDepth);
                }

                SkipWhitespace();
                if (IsAtEnd)
                {
                    throw CreateError("意外的输入结束");
                }

                char c = _json[_index];
                switch (c)
                {
                    case '{':
                        return ParseObject(depth);
                    case '[':
                        return ParseArray(depth);
                    case '"':
                        return ParseString();
                    case 't':
                        ExpectLiteral("true");
                        return true;
                    case 'f':
                        ExpectLiteral("false");
                        return false;
                    case 'n':
                        ExpectLiteral("null");
                        return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return ParseNumber();
                        }

                        throw CreateError("无法识别的字符 '" + c + "'");
                }
            }

            private Dictionary<string, object> ParseObject(int depth)
            {
                Expect('{');
                Dictionary<string, object> result = new Dictionary<string, object>();
                SkipWhitespace();
                if (IsAtEnd)
                {
                    throw CreateError("对象未闭合");
                }

                if (Peek() == '}')
                {
                    Advance();
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        throw CreateError("对象未闭合");
                    }

                    if (Peek() != '"')
                    {
                        throw CreateError("对象的键必须是字符串");
                    }

                    string key = ParseString();
                    SkipWhitespace();
                    Expect(':');
                    object value = ParseValue(depth + 1);
                    result[key] = value;

                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        throw CreateError("对象未闭合");
                    }

                    char next = Peek();
                    if (next == ',')
                    {
                        Advance();
                        SkipWhitespace();
                        if (IsAtEnd)
                        {
                            throw CreateError("对象未闭合");
                        }

                        if (Peek() == '}')
                        {
                            throw CreateError("对象中不允许存在多余的逗号");
                        }

                        continue;
                    }

                    if (next == '}')
                    {
                        Advance();
                        return result;
                    }

                    throw CreateError("对象中缺少 ',' 或 '}'");
                }
            }

            private List<object> ParseArray(int depth)
            {
                Expect('[');
                List<object> result = new List<object>();
                SkipWhitespace();
                if (IsAtEnd)
                {
                    throw CreateError("数组未闭合");
                }

                if (Peek() == ']')
                {
                    Advance();
                    return result;
                }

                while (true)
                {
                    object value = ParseValue(depth + 1);
                    result.Add(value);

                    SkipWhitespace();
                    if (IsAtEnd)
                    {
                        throw CreateError("数组未闭合");
                    }

                    char next = Peek();
                    if (next == ',')
                    {
                        Advance();
                        SkipWhitespace();
                        if (IsAtEnd)
                        {
                            throw CreateError("数组未闭合");
                        }

                        if (Peek() == ']')
                        {
                            throw CreateError("数组中不允许存在多余的逗号");
                        }

                        continue;
                    }

                    if (next == ']')
                    {
                        Advance();
                        return result;
                    }

                    throw CreateError("数组中缺少 ',' 或 ']'");
                }
            }

            private string ParseString()
            {
                Expect('"');
                StringBuilder builder = new StringBuilder();
                while (!IsAtEnd)
                {
                    char c = _json[_index];
                    if (c == '"')
                    {
                        Advance();
                        return builder.ToString();
                    }

                    if (c == '\\')
                    {
                        Advance();
                        if (IsAtEnd)
                        {
                            throw CreateError("字符串转义未完成");
                        }

                        char escaped = _json[_index];
                        Advance();
                        switch (escaped)
                        {
                            case '"':
                                builder.Append('"');
                                break;
                            case '\\':
                                builder.Append('\\');
                                break;
                            case '/':
                                builder.Append('/');
                                break;
                            case 'b':
                                builder.Append('\b');
                                break;
                            case 'f':
                                builder.Append('\f');
                                break;
                            case 'n':
                                builder.Append('\n');
                                break;
                            case 'r':
                                builder.Append('\r');
                                break;
                            case 't':
                                builder.Append('\t');
                                break;
                            case 'u':
                                builder.Append(ParseUnicodeEscape());
                                break;
                            default:
                                throw CreateError("非法的转义字符 '\\" + escaped + "'");
                        }
                    }
                    else
                    {
                        if (c < 0x20)
                        {
                            throw CreateError("字符串中不允许出现未转义的控制字符");
                        }

                        builder.Append(c);
                        Advance();
                    }
                }

                throw CreateError("字符串未闭合");
            }

            private char ParseUnicodeEscape()
            {
                int code = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (IsAtEnd)
                    {
                        throw CreateError("\\u 转义需要 4 位十六进制数字");
                    }

                    int digit = HexValue(_json[_index]);
                    if (digit < 0)
                    {
                        throw CreateError("\\u 转义包含非法的十六进制字符");
                    }

                    code = (code << 4) | digit;
                    Advance();
                }

                return (char)code;
            }

            private double ParseNumber()
            {
                int start = _index;
                if (Peek() == '-')
                {
                    Advance();
                }

                if (IsAtEnd)
                {
                    throw CreateError("数字不完整");
                }

                char first = Peek();
                if (first == '0')
                {
                    Advance();
                    if (!IsAtEnd && IsDigit(Peek()))
                    {
                        throw CreateError("数字不允许存在前导 0");
                    }
                }
                else if (first >= '1' && first <= '9')
                {
                    Advance();
                    while (!IsAtEnd && IsDigit(Peek()))
                    {
                        Advance();
                    }
                }
                else
                {
                    throw CreateError("数字格式非法");
                }

                if (!IsAtEnd && Peek() == '.')
                {
                    Advance();
                    if (IsAtEnd || !IsDigit(Peek()))
                    {
                        throw CreateError("小数点后缺少数字");
                    }

                    while (!IsAtEnd && IsDigit(Peek()))
                    {
                        Advance();
                    }
                }

                if (!IsAtEnd && (Peek() == 'e' || Peek() == 'E'))
                {
                    Advance();
                    if (!IsAtEnd && (Peek() == '+' || Peek() == '-'))
                    {
                        Advance();
                    }

                    if (IsAtEnd || !IsDigit(Peek()))
                    {
                        throw CreateError("指数部分缺少数字");
                    }

                    while (!IsAtEnd && IsDigit(Peek()))
                    {
                        Advance();
                    }
                }

                string text = _json.Substring(start, _index - start);
                double value;
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    || double.IsInfinity(value)
                    || double.IsNaN(value))
                {
                    throw CreateError("数字超出范围: " + text);
                }

                return value;
            }

            private void ExpectLiteral(string literal)
            {
                for (int i = 0; i < literal.Length; i++)
                {
                    if (IsAtEnd || _json[_index] != literal[i])
                    {
                        throw CreateError("无法识别的字面量，期望 '" + literal + "'");
                    }

                    Advance();
                }
            }

            private void Expect(char expected)
            {
                if (IsAtEnd || _json[_index] != expected)
                {
                    throw CreateError("期望字符 '" + expected + "'");
                }

                Advance();
            }

            private char Peek()
            {
                return _json[_index];
            }

            private void Advance()
            {
                char c = _json[_index];
                _index++;
                if (c == '\n')
                {
                    _line++;
                    _column = 1;
                }
                else
                {
                    _column++;
                }
            }

            private static bool IsDigit(char c)
            {
                return c >= '0' && c <= '9';
            }

            private static int HexValue(char c)
            {
                if (c >= '0' && c <= '9')
                {
                    return c - '0';
                }

                if (c >= 'a' && c <= 'f')
                {
                    return c - 'a' + 10;
                }

                if (c >= 'A' && c <= 'F')
                {
                    return c - 'A' + 10;
                }

                return -1;
            }
        }
    }

    /// <summary>
    /// 对 SimpleJson 解析结果的安全读取辅助方法。
    /// </summary>
    public static class JsonReader
    {
        public static string GetString(Dictionary<string, object> obj, string key, bool required = true, string defaultValue = null)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return defaultValue;
            }

            string text = value as string;
            if (text == null)
            {
                throw TypeError(key, "字符串");
            }

            return text;
        }

        public static int GetInt(Dictionary<string, object> obj, string key, bool required = true, int defaultValue = 0)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return defaultValue;
            }

            double number = ToDouble(value, key);
            if (number > int.MaxValue || number < int.MinValue || number != Math.Truncate(number))
            {
                throw new FormatException("字段 \"" + key + "\" 应为整数");
            }

            return (int)number;
        }

        public static float GetFloat(Dictionary<string, object> obj, string key, bool required = true, float defaultValue = 0f)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return defaultValue;
            }

            return (float)ToDouble(value, key);
        }

        public static float? GetNullableFloat(Dictionary<string, object> obj, string key)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                return null;
            }

            return (float)ToDouble(value, key);
        }

        public static bool GetBool(Dictionary<string, object> obj, string key, bool required = true, bool defaultValue = false)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return defaultValue;
            }

            if (!(value is bool))
            {
                throw TypeError(key, "布尔值");
            }

            return (bool)value;
        }

        public static List<string> GetStringList(Dictionary<string, object> obj, string key, bool required = true, List<string> defaultValue = null)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return defaultValue;
            }

            List<object> rawList = value as List<object>;
            if (rawList == null)
            {
                throw TypeError(key, "数组");
            }

            List<string> result = new List<string>(rawList.Count);
            for (int i = 0; i < rawList.Count; i++)
            {
                string item = rawList[i] as string;
                if (item == null)
                {
                    throw new FormatException("字段 \"" + key + "\" 的第 " + i + " 个元素应为字符串");
                }

                result.Add(item);
            }

            return result;
        }

        public static Dictionary<string, object> GetObject(Dictionary<string, object> obj, string key, bool required = true)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return null;
            }

            Dictionary<string, object> result = value as Dictionary<string, object>;
            if (result == null)
            {
                throw TypeError(key, "对象");
            }

            return result;
        }

        public static List<object> GetArray(Dictionary<string, object> obj, string key, bool required = true)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return null;
            }

            List<object> result = value as List<object>;
            if (result == null)
            {
                throw TypeError(key, "数组");
            }

            return result;
        }

        public static Dictionary<string, float> GetFloatMap(Dictionary<string, object> obj, string key, bool required = true)
        {
            object value;
            if (!TryGetValue(obj, key, out value) || value == null)
            {
                if (required)
                {
                    throw MissingField(key);
                }

                return null;
            }

            Dictionary<string, object> rawMap = value as Dictionary<string, object>;
            if (rawMap == null)
            {
                throw TypeError(key, "对象");
            }

            Dictionary<string, float> result = new Dictionary<string, float>();
            foreach (KeyValuePair<string, object> pair in rawMap)
            {
                if (pair.Value == null)
                {
                    throw new FormatException("字段 \"" + key + "\" 中 \"" + pair.Key + "\" 的数值不能为 null");
                }

                result[pair.Key] = (float)ToDouble(pair.Value, key + "." + pair.Key);
            }

            return result;
        }

        private static bool TryGetValue(Dictionary<string, object> obj, string key, out object value)
        {
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            if (key == null)
            {
                throw new ArgumentNullException("key");
            }

            return obj.TryGetValue(key, out value);
        }

        private static double ToDouble(object value, string key)
        {
            if (value is double)
            {
                return (double)value;
            }

            if (value is float)
            {
                return (float)value;
            }

            if (value is int)
            {
                return (int)value;
            }

            if (value is long)
            {
                return (long)value;
            }

            throw TypeError(key, "数字");
        }

        private static FormatException MissingField(string key)
        {
            return new FormatException("缺少必填字段: " + key);
        }

        private static FormatException TypeError(string key, string expected)
        {
            return new FormatException("字段 \"" + key + "\" 类型错误，应为" + expected);
        }
    }
}

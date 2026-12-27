using System;
using TMPro;

namespace SmartBlocks.UI
{
    /// <summary>
    /// Zero-allocation numeric and telemetry formatter writing directly into a fixed char buffer
    /// and committing to TextMeshPro via SetCharArray (0 B/frame GC during Flight monitoring).
    /// </summary>
    public sealed class SmartBlocksFormatter
    {
        private readonly char[] _buf;
        private int _len;

        public SmartBlocksFormatter(int capacity = 48)
        {
            _buf = new char[capacity];
        }

        public void Clear() => _len = 0;

        public void Append(char c)
        {
            if (_len < _buf.Length) _buf[_len++] = c;
        }

        public void Append(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            int n = s.Length;
            for (int i = 0; i < n && _len < _buf.Length; i++)
                _buf[_len++] = s[i];
        }

        public void AppendInt(long value, int minDigits = 1, bool thousands = false)
        {
            if (value < 0)
            {
                Append('-');
                value = value == long.MinValue ? long.MaxValue : -value;
            }
            WriteULong((ulong)value, minDigits, thousands);
        }

        public void AppendFixed(double value, int decimals, bool thousands = false)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                Append("--");
                return;
            }
            if (value < 0.0)
            {
                Append('-');
                value = -value;
            }

            double scale = 1.0;
            for (int i = 0; i < decimals; i++) scale *= 10.0;

            double scaled = Math.Round(value * scale);
            ulong total = scaled >= (double)ulong.MaxValue ? ulong.MaxValue : (ulong)scaled;
            ulong div = (ulong)scale;
            ulong intPart = decimals > 0 ? total / div : total;
            ulong fracPart = decimals > 0 ? total % div : 0;

            WriteULong(intPart, 1, thousands);
            if (decimals > 0)
            {
                Append('.');
                WriteULong(fracPart, decimals, false);
            }
        }

        private void WriteULong(ulong v, int minDigits, bool thousands)
        {
            int start = _len;
            int digits = 0;
            do
            {
                if (thousands && digits > 0 && (digits % 3) == 0)
                    Append(',');
                Append((char)('0' + (v % 10)));
                v /= 10;
                digits++;
            } while (v > 0 || digits < minDigits);

            int lo = start;
            int hi = _len - 1;
            while (lo < hi)
            {
                char tmp = _buf[lo];
                _buf[lo] = _buf[hi];
                _buf[hi] = tmp;
                lo++;
                hi--;
            }
        }

        public void Commit(TMP_Text target)
        {
            if (target != null)
                target.SetCharArray(_buf, 0, _len);
        }
    }
}

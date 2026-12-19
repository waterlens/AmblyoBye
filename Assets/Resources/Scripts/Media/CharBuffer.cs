using System;

namespace AmblyoBye.Media
{
    /// <summary>Growing char array. Many short texts are packed into one block, so that a search walks memory linearly.</summary>
    internal sealed class CharBuffer
    {
        private char[] _items;

        public CharBuffer(int capacity)
        {
            _items = new char[Math.Max(16, capacity)];
        }

        public int Length { get; private set; }

        public void Append(char value)
        {
            if (Length == _items.Length)
            {
                Array.Resize(ref _items, _items.Length * 2);
            }

            _items[Length++] = value;
        }

        public char[] ToArray()
        {
            var result = new char[Length];
            Array.Copy(_items, result, Length);
            return result;
        }
    }
}

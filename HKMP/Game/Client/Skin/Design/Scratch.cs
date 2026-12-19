using System;
using System.Collections.Generic;

namespace Hkmp.Game.Client.Skin.Design;

/// <summary>
/// Memory that is used again for each picture. Otherwise the game would stop often to free the memory of hundreds of pictures.
/// The arrays can be longer than needed.
/// </summary>
internal static class Scratch {
    [ThreadStatic]
    private static Store<bool[]> _flags;

    [ThreadStatic]
    private static Store<float[]> _numbers;

    [ThreadStatic]
    private static Store<List<int>> _lists;

    /// <summary>
    /// Make everything of this thread available again, because the previous picture is finished.
    /// </summary>
    public static void Reset() {
        (_flags ??= new Store<bool[]>()).Used = 0;
        (_numbers ??= new Store<float[]>()).Used = 0;
        (_lists ??= new Store<List<int>>()).Used = 0;
    }

    /// <summary>
    /// Get an array in which everything is false.
    /// </summary>
    public static bool[] GetFlags(int size) {
        ref var flags = ref _flags.Next();
        if (flags == null || flags.Length < size) {
            flags = new bool[size + size / 4];
        } else {
            Array.Clear(flags, 0, size);
        }

        return flags;
    }

    /// <summary>
    /// Get an array with any numbers.
    /// </summary>
    public static float[] GetNumbers(int size) {
        ref var numbers = ref _numbers.Next();
        if (numbers == null || numbers.Length < size) {
            numbers = new float[size + size / 4];
        }

        return numbers;
    }

    /// <summary>
    /// Get an empty list.
    /// </summary>
    public static List<int> GetList() {
        ref var list = ref _lists.Next();
        list ??= [];
        list.Clear();
        return list;
    }

    private class Store<T> {
        private T[] _items = new T[16];
        public int Used;

        public ref T Next() {
            if (Used == _items.Length) {
                Array.Resize(ref _items, Used * 2);
            }

            return ref _items[Used++];
        }
    }
}

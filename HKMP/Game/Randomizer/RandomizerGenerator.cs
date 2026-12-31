// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;

namespace Hkmp.Game.Randomizer;

/// <summary>
/// Mixes up the items of <see cref="RandomizerLogic"/> so that everything can be reached. The same seed gives the same result
/// on every computer. Uses nothing of the game, so it can be tested without it.
/// </summary>
internal static class RandomizerGenerator {
    /// <summary>
    /// How often to start over with a seed if there was no reachable place left for an item. It has never needed more than a few.
    /// </summary>
    private const int MaxTries = 1000;

    /// <summary>
    /// Random numbers that are the same everywhere (SplitMix64). System.Random can be different in another version of .NET.
    /// </summary>
    private class Numbers(ulong state) {
        private ulong _state = state;

        /// <summary>
        /// Get a number from zero up to but not including the given one.
        /// </summary>
        public int Next(int count) {
            unchecked {
                _state += 0x9E3779B97F4A7C15UL;
                var value = _state;
                value = (value ^ value >> 30) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ value >> 27) * 0x94D049BB133111EBUL;
                value ^= value >> 31;
                return (int) (value % (ulong) count);
            }
        }

        public void Shuffle<T>(List<T> list) {
            for (var i = list.Count - 1; i > 0; i--) {
                var other = Next(i + 1);
                (list[i], list[other]) = (list[other], list[i]);
            }
        }
    }

    /// <summary>
    /// Get the item for each place.
    /// </summary>
    public static Dictionary<string, string> Generate(uint seed) {
        var numbers = new Numbers(seed);
        for (var i = 0; i < MaxTries; i++) {
            if (TryGenerate(numbers) is { } items && CanFinish(items)) {
                var result = new Dictionary<string, string>();
                for (var place = 0; place < items.Length; place++) {
                    result[RandomizerLogic.Places[place].Name] = items[place];
                }

                return result;
            }
        }

        return new Dictionary<string, string>();
    }

    /// <summary>
    /// Put the items that open the way somewhere first, each where the player can get to with only the others that are not
    /// placed yet. So no item is behind itself. The rest goes anywhere.
    /// </summary>
    /// <returns>The item by the index of the place, or null if an item had no place left.</returns>
    private static string[] TryGenerate(Numbers numbers) {
        var places = RandomizerLogic.Places;
        var result = new string[places.Length];

        var keyItems = new List<string>();
        var others = new List<string>();
        foreach (var place in places) {
            (RandomizerLogic.IsKeyItem(place.Item) ? keyItems : others).Add(place.Item);
        }

        numbers.Shuffle(keyItems);
        while (keyItems.Count > 0) {
            var item = keyItems[keyItems.Count - 1];
            keyItems.RemoveAt(keyItems.Count - 1);

            var free = new List<int>();
            var reachable = GetReachable(result, keyItems);
            for (var i = 0; i < places.Length; i++) {
                if (reachable[i] && result[i] == null) {
                    free.Add(i);
                }
            }

            if (free.Count == 0) {
                return null;
            }

            result[free[numbers.Next(free.Count)]] = item;
        }

        numbers.Shuffle(others);

        // A grub that the Grubfather gives for having enough grubs could not be found if it was needed for that
        for (var i = 0; i < places.Length; i++) {
            if (result[i] == null && places[i].Grubs > 0) {
                var index = others.FindIndex(item => item != RandomizerLogic.Grub);
                result[i] = others[index];
                others.RemoveAt(index);
            }
        }

        for (var i = 0; i < places.Length; i++) {
            if (result[i] == null) {
                result[i] = others[others.Count - 1];
                others.RemoveAt(others.Count - 1);
            }
        }

        return result;
    }

    /// <summary>
    /// Get the places that the player can get to, by picking up what is there until nothing new opens.
    /// </summary>
    /// <param name="items">The item by the index of the place, null where there is none yet.</param>
    /// <param name="owned">What the player has already.</param>
    private static bool[] GetReachable(string[] items, IEnumerable<string> owned) {
        var state = new RandomizerLogic.State(owned);
        var reachable = new bool[items.Length];

        bool isChanged;
        do {
            isChanged = state.Update();
            for (var i = 0; i < items.Length; i++) {
                if (reachable[i] || !state.CanReach(RandomizerLogic.Places[i])) {
                    continue;
                }

                reachable[i] = true;
                isChanged = true;
                if (items[i] != null) {
                    state.Add(items[i]);
                }
            }
        } while (isChanged);

        return reachable;
    }

    /// <summary>
    /// Whether a player who starts with nothing gets to every place and to the end of the game.
    /// </summary>
    private static bool CanFinish(string[] items) {
        if (items.Contains(null) || GetReachable(items, []).Contains(false)) {
            return false;
        }

        var state = new RandomizerLogic.State(items);
        while (state.Update()) {
        }

        return state.Has(RandomizerLogic.Ending);
    }
}

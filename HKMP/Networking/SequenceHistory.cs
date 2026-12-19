using System.Collections;

namespace Hkmp.Networking;

/// <summary>
/// Thread-safe memory of the sequence numbers of which the reliable data was handled, to recognise data that arrives twice.
/// It only keeps the latest numbers, so a number is forgotten long before the sequence wraps around and uses it again.
/// </summary>
internal class SequenceHistory {
    /// <summary>
    /// The number of sequence numbers to remember, which is more than a minute at the highest send rate.
    /// </summary>
    public const int Size = 4096;

    /// <summary>
    /// Object for locking asynchronous access.
    /// </summary>
    private readonly object _lock = new();

    /// <summary>
    /// For every possible sequence number, whether it is remembered.
    /// </summary>
    private readonly BitArray _isRemembered = new(ushort.MaxValue + 1);

    /// <summary>
    /// The remembered numbers in the order that they were added. After the last index, the oldest ones are overwritten.
    /// </summary>
    private readonly ushort[] _numbers = new ushort[Size];

    /// <summary>
    /// The index in the array of the next number.
    /// </summary>
    private int _index;

    /// <summary>
    /// Whether the array is full, in which case every new number replaces the oldest one.
    /// </summary>
    private bool _isFull;

    /// <summary>
    /// Remember the given sequence number.
    /// </summary>
    /// <param name="sequence">The sequence number.</param>
    /// <returns>true if the number is new; false if it was remembered already.</returns>
    public bool Add(ushort sequence) {
        lock (_lock) {
            if (_isRemembered[sequence]) {
                return false;
            }

            if (_isFull) {
                _isRemembered[_numbers[_index]] = false;
            }

            _isRemembered[sequence] = true;
            _numbers[_index] = sequence;

            _index++;
            if (_index == Size) {
                _index = 0;
                _isFull = true;
            }

            return true;
        }
    }

    /// <summary>
    /// Forget all sequence numbers.
    /// </summary>
    public void Clear() {
        lock (_lock) {
            _isRemembered.SetAll(false);
            _index = 0;
            _isFull = false;
        }
    }
}

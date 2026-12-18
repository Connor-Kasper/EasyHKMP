// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Security.Cryptography;
using System.Text;

namespace Hkmp.Networking;

/// <summary>
/// Short codes that let a player join a host over Steam without exchanging addresses. A code holds the Steam account
/// number of the host (32 bits), a PIN that is random for each hosted session (23 bits) and a checksum to catch typos
/// (5 bits), written as 12 characters that are hard to confuse: "ABCD-EFGH-JKMN".
/// </summary>
internal static class JoinCode {
    /// <summary>
    /// The alphabet of the code (Crockford base 32, which has no I, L, O or U).
    /// </summary>
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>
    /// The number of characters in a code, excluding dashes.
    /// </summary>
    private const int Length = 12;

    /// <summary>
    /// The number of bits in the PIN.
    /// </summary>
    private const int PinBits = 23;

    /// <summary>
    /// The part of a SteamID64 that is the same for every regular user account.
    /// </summary>
    private const ulong SteamIdBase = 0x0110000100000000UL;

    /// <summary>
    /// Create a random PIN, which is never 0 since that means "no PIN".
    /// </summary>
    public static uint CreatePin() {
        var bytes = new byte[4];
        using var random = RandomNumberGenerator.Create();

        uint pin;
        do {
            random.GetBytes(bytes);
            pin = System.BitConverter.ToUInt32(bytes, 0) & ((1u << PinBits) - 1);
        } while (pin == 0);

        return pin;
    }

    /// <summary>
    /// Create the code for the given host and PIN.
    /// </summary>
    public static string Encode(ulong steamId, uint pin) {
        var data = ((steamId & 0xFFFFFFFFUL) << PinBits) | (pin & ((1u << PinBits) - 1));
        var value = (data << 5) | Checksum(data);

        var builder = new StringBuilder();
        for (var i = Length - 1; i >= 0; i--) {
            builder.Append(Alphabet[(int) ((value >> (i * 5)) & 31)]);
            if (i % 4 == 0 && i != 0) {
                builder.Append('-');
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Try to read a code. Case, spaces and dashes do not matter.
    /// </summary>
    /// <returns>True if the code is complete and has no typos, false otherwise.</returns>
    public static bool TryDecode(string code, out ulong steamId, out uint pin) {
        steamId = 0;
        pin = 0;

        if (code == null) {
            return false;
        }

        var value = 0UL;
        var count = 0;
        foreach (var rawCharacter in code.ToUpperInvariant()) {
            if (rawCharacter == '-' || char.IsWhiteSpace(rawCharacter)) {
                continue;
            }

            var character = rawCharacter switch {
                'O' => '0',
                'I' or 'L' => '1',
                _ => rawCharacter
            };

            var index = Alphabet.IndexOf(character);
            if (index < 0 || ++count > Length) {
                return false;
            }

            value = (value << 5) | (uint) index;
        }

        var data = value >> 5;
        if (count != Length || Checksum(data) != (value & 31)) {
            return false;
        }

        var account = data >> PinBits;
        pin = (uint) (data & ((1u << PinBits) - 1));
        steamId = SteamIdBase | account;

        return account != 0 && pin != 0;
    }

    /// <summary>
    /// Checksum over the base 32 digits of the data. Every digit has an odd weight, so any single wrong character is
    /// detected.
    /// </summary>
    private static ulong Checksum(ulong data) {
        var sum = 7UL;
        for (var weight = 1UL; data != 0; data >>= 5, weight += 2) {
            sum += (data & 31) * weight;
        }

        return sum & 31;
    }
}

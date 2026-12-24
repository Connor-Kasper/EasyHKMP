// Part of Easy HKMP (2026-12), licensed under LGPL-2.1 like HKMP. See FORK_CHANGES.md.
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Hkmp.Networking;

/// <summary>
/// Short codes that let a player join a host without exchanging addresses. A code for Steam holds the Steam account
/// number of the host (32 bits), a PIN that is random for each hosted session (23 bits) and a checksum to catch typos
/// (5 bits), written as 12 characters that are hard to confuse: "ABCD-EFGH-JKMN". A code that works without Steam holds the
/// IP address (32 bits) and port (16 bits) of the host instead of the account number, and has 16 characters.
/// </summary>
internal static class JoinCode {
    /// <summary>
    /// The alphabet of the code (Crockford base 32, which has no I, L, O or U).
    /// </summary>
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>
    /// The number of characters in a code for Steam, excluding dashes.
    /// </summary>
    private const int Length = 12;

    /// <summary>
    /// The number of characters in a code with an IP address: 10 for the address and port, 5 for the PIN and the checksum.
    /// </summary>
    private const int DirectLength = 16;

    /// <summary>
    /// The number of characters for the PIN in a code with an IP address.
    /// </summary>
    private const int DirectPinLength = 5;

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
    /// Create the code for the given Steam user and PIN.
    /// </summary>
    public static string Encode(ulong steamId, uint pin) =>
        Write(GetDigits(((steamId & 0xFFFFFFFFUL) << PinBits) | (pin & ((1u << PinBits) - 1)), Length - 1));

    /// <summary>
    /// Create the code for the given IPv4 address, port and PIN.
    /// </summary>
    public static string Encode(IPAddress address, int port, uint pin) {
        var host = address.GetAddressBytes().Aggregate(0UL, (value, part) => (value << 8) | part);

        return Write([
            ..GetDigits((host << 16) | (ushort) port, DirectLength - DirectPinLength - 1),
            ..GetDigits(pin, DirectPinLength)
        ]);
    }

    /// <summary>
    /// Try to read a code for Steam. Case, spaces and dashes do not matter.
    /// </summary>
    /// <returns>True if the code is complete and has no typos, false otherwise.</returns>
    public static bool TryDecode(string code, out ulong steamId, out uint pin) {
        steamId = 0;
        pin = 0;

        if (!TryRead(code, Length, out var digits)) {
            return false;
        }

        var data = GetValue(digits);
        var account = data >> PinBits;
        pin = (uint) (data & ((1u << PinBits) - 1));
        steamId = SteamIdBase | account;

        return account != 0 && pin != 0;
    }

    /// <summary>
    /// Try to read a code with an IP address. Case, spaces and dashes do not matter.
    /// </summary>
    /// <returns>True if the code is complete and has no typos, false otherwise.</returns>
    public static bool TryDecode(string code, out IPAddress address, out int port, out uint pin) {
        address = null;
        port = 0;
        pin = 0;

        if (!TryRead(code, DirectLength, out var digits)) {
            return false;
        }

        var host = GetValue(digits.Take(digits.Count - DirectPinLength));
        pin = (uint) GetValue(digits.Skip(digits.Count - DirectPinLength));
        port = (int) (host & 0xFFFF);
        host >>= 16;
        if (host > uint.MaxValue) {
            return false;
        }

        address = new IPAddress([(byte) (host >> 24), (byte) (host >> 16), (byte) (host >> 8), (byte) host]);

        return port != 0 && pin != 0 && address.AddressFamily == AddressFamily.InterNetwork;
    }

    /// <summary>
    /// Split a number into digits of the alphabet, starting with the highest one.
    /// </summary>
    private static List<int> GetDigits(ulong value, int count) =>
        Enumerable.Range(0, count).Select(i => (int) ((value >> ((count - 1 - i) * 5)) & 31)).ToList();

    /// <summary>
    /// The opposite of <see cref="GetDigits"/>.
    /// </summary>
    private static ulong GetValue(IEnumerable<int> digits) =>
        digits.Aggregate(0UL, (value, digit) => (value << 5) | (uint) digit);

    /// <summary>
    /// Write digits as a code, with the checksum behind them.
    /// </summary>
    private static string Write(List<int> digits) {
        var characters = digits.Append(Checksum(digits)).Select(digit => Alphabet[digit]).ToArray();

        return string.Join("-", Enumerable.Range(0, characters.Length / 4).Select(i => new string(characters, i * 4, 4)));
    }

    /// <summary>
    /// Try to read the digits of a code with the given number of characters, without the checksum.
    /// </summary>
    private static bool TryRead(string code, int length, out List<int> digits) {
        digits = [];
        if (code == null) {
            return false;
        }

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
            if (index < 0 || digits.Count == length) {
                return false;
            }

            digits.Add(index);
        }

        if (digits.Count != length) {
            return false;
        }

        var checksum = digits[length - 1];
        digits.RemoveAt(length - 1);
        return Checksum(digits) == checksum;
    }

    /// <summary>
    /// Checksum over the digits of a code. Every digit has an odd weight, so any single wrong character is detected.
    /// </summary>
    private static int Checksum(List<int> digits) {
        var sum = 7;
        for (var i = 0; i < digits.Count; i++) {
            sum += digits[digits.Count - 1 - i] * (2 * i + 1);
        }

        return sum & 31;
    }
}

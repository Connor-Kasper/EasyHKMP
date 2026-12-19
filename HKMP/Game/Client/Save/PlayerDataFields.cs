using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace Hkmp.Game.Client.Save;

/// <summary>
/// Fast access to the fields of <see cref="PlayerData"/>. All of them are checked in each frame, and with reflection that
/// creates so much garbage that the game stops noticeably every time it is collected.
/// </summary>
internal static class PlayerDataFields {
    /// <summary>
    /// Create a method that checks whether a field differs between two instances.
    /// </summary>
    public static Func<PlayerData, PlayerData, bool> CreateChangeCheck(FieldInfo field) {
        var current = Expression.Parameter(typeof(PlayerData));
        var last = Expression.Parameter(typeof(PlayerData));
        Expression currentValue = Expression.Field(current, field);
        Expression lastValue = Expression.Field(last, field);

        var type = field.FieldType;
        if (type.IsEnum) {
            type = Enum.GetUnderlyingType(type);
            currentValue = Expression.Convert(currentValue, type);
            lastValue = Expression.Convert(lastValue, type);
        }

        // The operators of some types, such as vectors, also call values equal that differ a little
        var isEqual = type == typeof(string)
            ? Expression.Call(typeof(string).GetMethod("Equals", [type, type])!, currentValue, lastValue)
            : Expression.Call(currentValue, type.GetMethod("Equals", [type])!, lastValue);

        return Expression.Lambda<Func<PlayerData, PlayerData, bool>>(Expression.Not(isEqual), current, last).Compile();
    }

    /// <summary>
    /// Get the value of a field.
    /// </summary>
    public static T Get<T>(PlayerData playerData, string name) {
        if (!Getters<T>.ByName.TryGetValue(name, out var getter)) {
            var parameter = Expression.Parameter(typeof(PlayerData));
            getter = Expression.Lambda<Func<PlayerData, T>>(Expression.Field(parameter, name), parameter).Compile();
            Getters<T>.ByName[name] = getter;
        }

        return getter.Invoke(playerData);
    }

    /// <summary>
    /// The methods that get the fields of a type.
    /// </summary>
    private static class Getters<T> {
        public static readonly Dictionary<string, Func<PlayerData, T>> ByName = new();
    }
}

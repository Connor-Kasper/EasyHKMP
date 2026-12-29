// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hkmp.Api.Command.Server;
using Hkmp.Game.Server;
using Hkmp.Game.Settings;
using Hkmp.Networking.Packet.Data;

namespace Hkmp.Game.Command.Server;

/// <summary>
/// Command for managing server settings.
/// </summary>
internal class SettingsCommand : IServerCommand {
    /// <inheritdoc />
    public string Trigger => "/set";

    /// <inheritdoc />
    public string[] Aliases => [];

    /// <inheritdoc />
    public bool AuthorizedOnly => true;

    /// <summary>
    /// The server manager instance.
    /// </summary>
    private readonly ServerManager _serverManager;

    /// <summary>
    /// The server settings.
    /// </summary>
    protected readonly ServerSettings ServerSettings;

    public SettingsCommand(ServerManager serverManager, ServerSettings serverSettings) {
        _serverManager = serverManager;
        ServerSettings = serverSettings;
    }

    /// <inheritdoc />
    public virtual void Execute(ICommandSender commandSender, string[] args) {
        if (args.Length < 2) {
            commandSender.SendMessage($"Type {Trigger}, a setting and its new value, such as: {Trigger} pvp on");
            SendList("On or off: ", typeof(bool));
            SendList("Damage in masks: ", typeof(byte));
            return;

            // A message has a maximum length
            void SendList(string text, Type type) {
                foreach (var setting in GetSettings(type)) {
                    if (text.Length + setting.Length + 2 > ChatMessage.MaxMessageLength) {
                        commandSender.SendMessage(text);
                        text = "";
                    }

                    text += (text == "" || text.EndsWith(": ") ? "" : ", ") + setting;
                }

                commandSender.SendMessage(text);
            }
        }

        var settingName = args[1].ToLower().Replace("_", "").Replace("-", "");

        var propertyInfos = typeof(ServerSettings).GetProperties();

        PropertyInfo settingProperty = null;
        foreach (var prop in propertyInfos) {
            // Check if the property name in lower case equals the argument
            if (prop.Name.ToLower().Equals(settingName)) {
                settingProperty = prop;
                break;
            }
            
            // Alternatively check for the alias attribute and all aliases
            var aliasAttribute = prop.GetCustomAttribute<SettingAliasAttribute>();
            if (aliasAttribute != null) {
                if (aliasAttribute.Aliases.Contains(settingName)) {
                    settingProperty = prop;
                    break;
                }
            }
        }

        if (settingProperty == null || !settingProperty.CanRead) {
            commandSender.SendMessage($"There is no setting '{args[1]}'. Type {Trigger} to see all of them");
            return;
        }
        
        var propName = settingProperty.Name;

        if (args.Length < 3) {
            // The user only supplied the name of the setting, so we print its value
            var currentValue = settingProperty.GetValue(ServerSettings, null);

            commandSender.SendMessage($"{GetName(settingProperty)} is {Format(currentValue)}");
            return;
        }

        var newValueString = args[2];

        if (propName == nameof(ServerSettings.StartNextToHost) && !_serverManager.IsHost(commandSender)) {
            commandSender.SendMessage(ServerManager.HostOnlyMessage);
            return;
        }

        if (!settingProperty.CanWrite) {
            commandSender.SendMessage($"Could not change value of setting with name: {propName} (non-writable)");
            return;
        }

        object newValueObject;

        if (settingProperty.PropertyType == typeof(bool)) {
            switch (newValueString.ToLower()) {
                case "on" or "true" or "yes" or "1":
                    newValueObject = true;
                    break;
                case "off" or "false" or "no" or "0":
                    newValueObject = false;
                    break;
                default:
                    commandSender.SendMessage($"{GetName(settingProperty)} can be on or off");
                    return;
            }
        } else if (settingProperty.PropertyType == typeof(byte)) {
            if (!byte.TryParse(newValueString, out var newValueByte)) {
                commandSender.SendMessage($"{GetName(settingProperty)} can be a number from 0 to 255");
                return;
            }

            newValueObject = newValueByte;
        } else {
            commandSender.SendMessage(
                $"Could not change value of setting with name: {propName} (unhandled type)");
            return;
        }

        if (settingProperty.GetValue(ServerSettings).Equals(newValueObject)) {
            commandSender.SendMessage($"{GetName(settingProperty)} is already {Format(newValueObject)}");
            return;
        }

        settingProperty.SetValue(ServerSettings, newValueObject, null);

        // The second one is only an amount of the first one, so they go on and off together
        if (propName == nameof(ServerSettings.HasDoubleBossHealth) && ServerSettings.HasDoubleBossHealth) {
            ServerSettings.HasBossHealth = true;
        } else if (propName == nameof(ServerSettings.HasBossHealth) && !ServerSettings.HasBossHealth) {
            ServerSettings.HasDoubleBossHealth = false;
        }

        commandSender.SendMessage($"{GetName(settingProperty)} is now {Format(newValueObject)}");

        _serverManager.OnUpdateServerSettings();
    }

    /// <summary>
    /// Get the settings of a type with their current values, by the short names that can be typed.
    /// </summary>
    private IEnumerable<string> GetSettings(Type type) => typeof(ServerSettings).GetProperties()
        .Where(prop => prop.PropertyType == type && prop.CanRead && prop.CanWrite)
        .Select(prop => $"{GetName(prop)} ({Format(prop.GetValue(ServerSettings, null))})");

    private static string GetName(PropertyInfo property) =>
        property.GetCustomAttribute<SettingAliasAttribute>()?.Aliases.FirstOrDefault() ?? property.Name.ToLower();

    private static string Format(object value) => value is bool isOn ? isOn ? "on" : "off" : value?.ToString();
}

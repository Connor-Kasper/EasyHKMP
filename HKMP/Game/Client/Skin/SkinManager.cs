using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Hkmp.Game.SkinSharing;
using Hkmp.Util;
using UnityEngine;
using Logger = Hkmp.Logging.Logger;

namespace Hkmp.Game.Client.Skin;

/// <summary>
/// Class that manages skins for player objects. The skin of another player is found by its hash, either in the Skins folder or
/// among the skins that were received. Textures are only loaded while someone uses them.
/// </summary>
internal class SkinManager {
    /// <summary>
    /// The number of skins that stay loaded although nobody uses them, so players who come back have their skin at once.
    /// </summary>
    private const int MaxUnusedSkins = 2;

    /// <summary>
    /// The skins with textures by their files.
    /// </summary>
    private readonly Dictionary<SkinFiles, PlayerSkin> _loadedSkins = new();

    /// <summary>
    /// The hash of the skin that each object of another player should have, or null for the default skin.
    /// </summary>
    private readonly Dictionary<GameObject, string> _playerHashes = new();

    /// <summary>
    /// The files of received skins by their hash, or null while they are being checked.
    /// </summary>
    private readonly Dictionary<string, SkinFiles> _receivedSkins = new();

    /// <summary>
    /// The fallback skin to use.
    /// </summary>
    private PlayerSkin _defaultPlayerSkin;

    /// <summary>
    /// The pictures in the default knight and sprint textures.
    /// </summary>
    private tk2dSpriteDefinition[] _knightSprites, _sprintSprites;

    /// <summary>
    /// Whether the hashes of the skins in the Skins folder are still being calculated.
    /// </summary>
    private bool _isHashing;

    /// <summary>
    /// The skins in the Skins folder that were found last.
    /// </summary>
    private List<InstalledSkin> _lastFound;

    /// <summary>
    /// The skins that everyone has, and then those in the Skins folder in the order of their names.
    /// </summary>
    public List<InstalledSkin> Skins { get; private set; } = [];

    /// <summary>
    /// Messages for the player about what is wrong in the Skins folder.
    /// </summary>
    public List<string> Problems { get; private set; } = [];

    /// <summary>
    /// The knight texture of the default skin, or null if the player was not in the world yet.
    /// </summary>
    public Texture DefaultKnightTexture => _defaultPlayerSkin?.KnightTexture;

    /// <summary>
    /// The skin that the local player wears, or null for the default skin.
    /// </summary>
    public InstalledSkin LocalSkin { get; private set; }

    /// <summary>
    /// Event for when the Skins folder was read again.
    /// </summary>
    public event Action ReloadedEvent;

    /// <summary>
    /// Event for when the hashes of the skins in the Skins folder are known.
    /// </summary>
    public event Action HashedEvent;

    /// <summary>
    /// Event for when a skin is needed that is not on this computer, with its hash.
    /// </summary>
    public event Action<string> MissingEvent;

    /// <summary>
    /// Initialize the skin manager by finding all the skins.
    /// </summary>
    public void Initialize() {
        FindSkins();
    }

    /// <summary>
    /// Register hooks for skin-related operations.
    /// </summary>
    public void RegisterHooks() {
        // Only when the local player object is created can we retrieve the default materials from it,
        // so we register this on HeroController Start
        CustomHooks.HeroControllerStartAction += HeroControllerOnStart;
    }

    /// <summary>
    /// Deregister hooks for skin-related operations.
    /// </summary>
    public void DeregisterHooks() {
        CustomHooks.HeroControllerStartAction -= HeroControllerOnStart;
    }

    /// <summary>
    /// Read the Skins folder again, so new skins can be used without starting the game again.
    /// </summary>
    public void Reload() {
        // The files can be different now
        foreach (var skin in _loadedSkins.Values) {
            skin.Destroy();
        }

        _loadedSkins.Clear();

        FindSkins();

        var name = LocalSkin?.Name;
        LocalSkin = Skins.FirstOrDefault(skin => skin.Name == name);
        ApplyAll();

        ReloadedEvent?.Invoke();
    }

    /// <summary>
    /// Find the skins and calculate their hashes in the background.
    /// </summary>
    private void FindSkins() {
        var skins = SkinLoader.FindSkins(out var problems);
        Skins = [..BuiltInSkins.Skins, ..skins];
        _lastFound = skins;
        Problems = problems;
        _isHashing = true;

        Task.Run(() => {
            var hashes = new List<string>();
            var hashProblems = new List<string>();

            foreach (var skin in skins) {
                var hash = ReadPackage(skin.Files, out var problem)?.Hash;
                hashes.Add(hash);
                if (hash == null) {
                    Logger.Warn($"Skin '{skin.Name}' can't be shared: {problem}");
                    hashProblems.Add($"Other players can't see '{skin.Name}': {problem}");
                }
            }

            ThreadUtil.RunActionOnMainThread(() => {
                // Ignore it if the folder was read again in the meantime
                if (skins != _lastFound) {
                    return;
                }

                for (var i = 0; i < skins.Count; i++) {
                    skins[i].Hash = hashes[i];
                }

                problems.AddRange(hashProblems);
                _isHashing = false;
                ApplyAll();

                HashedEvent?.Invoke();
            });
        });
    }

    /// <summary>
    /// Read the files of a skin in the form in which they are sent. Should not be called on the main thread.
    /// </summary>
    /// <param name="files">The files.</param>
    /// <param name="problem">Why the skin can't be sent, or null.</param>
    /// <returns>The package, or null if the skin can't be sent.</returns>
    public static SkinPackage ReadPackage(SkinFiles files, out string problem) {
        try {
            return SkinPackage.Create(
                File.ReadAllBytes(files.KnightPath),
                files.SprintPath == null ? null : File.ReadAllBytes(files.SprintPath),
                out problem
            );
        } catch (Exception e) {
            problem = $"it can't be read ({e.Message})";
            return null;
        }
    }

    /// <summary>
    /// Callback method for when the HeroController is started so we can store the default skin and initialize sprites.
    /// </summary>
    private void HeroControllerOnStart() {
        StoreDefaultPlayerSkin();
        InitializeSpritesOnLocalPlayer(HeroController.instance.gameObject);
        ApplyLocal();
    }

    /// <summary>
    /// This method loads the Sprint animation on the local player to ensure that whenever the animation
    /// library is copied for skin purposes, it doesn't lack the instantiations of that animation.
    ///
    /// Note: when expanding the skin system to more sprites, update this method as well.
    /// </summary>
    /// <param name="gameObject">The GameObject of the local player.</param>
    private void InitializeSpritesOnLocalPlayer(GameObject gameObject) {
        var spriteAnimator = gameObject.GetComponent<tk2dSpriteAnimator>();
        if (spriteAnimator == null) {
            Logger.Warn("Tried to initialize sprites on local player, but SpriteAnimator is null");
            return;
        }

        var firstSpriteFrame = spriteAnimator.GetClipByName("Sprint").frames[0];
        spriteAnimator.SetSprite(firstSpriteFrame.spriteCollection, firstSpriteFrame.spriteId);

        firstSpriteFrame = spriteAnimator.GetClipByName("Slug Idle").frames[0];
        spriteAnimator.SetSprite(firstSpriteFrame.spriteCollection, firstSpriteFrame.spriteId);

        Logger.Debug("Initialized sprites on local player");
    }

    /// <summary>
    /// Update the skin of another player. They have the default skin until theirs is available.
    /// </summary>
    /// <param name="playerObject">The GameObject representing the player to update.</param>
    /// <param name="skinHash">The hash of the skin to apply, or null for the default skin.</param>
    public void UpdatePlayerSkin(GameObject playerObject, string skinHash) {
        if (playerObject == null) {
            return;
        }

        // The objects of players are destroyed when the game is left
        foreach (var destroyedObject in _playerHashes.Keys.Where(other => other == null).ToList()) {
            _playerHashes.Remove(destroyedObject);
        }

        _playerHashes[playerObject] = skinHash;
        Apply(playerObject, skinHash);
        UnloadUnused(MaxUnusedSkins);
    }

    /// <summary>
    /// Forget the skin of another player whose object is no longer used.
    /// </summary>
    /// <param name="playerObject">The GameObject representing the player, or null.</param>
    public void ForgetPlayer(GameObject playerObject) {
        if (playerObject != null) {
            _playerHashes.Remove(playerObject);
        }
    }

    /// <summary>
    /// Updates the local player skin to the skin with the given ID. An ID of 0 or an ID that doesn't have a skin will result
    /// in the default skin.
    /// </summary>
    /// <param name="skinId">The ID of the skin to apply.</param>
    public void UpdateLocalPlayerSkin(byte skinId) {
        LocalSkin = Skins.FirstOrDefault(skin => skin.Id == skinId);
        if (LocalSkin == null && skinId != 0) {
            Logger.Warn($"Tried to update skin with ID: {skinId}, but there was no such skin");
        }

        ApplyLocal();
        UnloadUnused(MaxUnusedSkins);
    }

    /// <summary>
    /// Reset all players to the default skin.
    /// </summary>
    public void ResetAll() {
        LocalSkin = null;
        foreach (var playerObject in _playerHashes.Keys.ToList()) {
            _playerHashes[playerObject] = null;
        }

        ApplyAll();
        UnloadUnused(0);
    }

    /// <summary>
    /// Look for the skin of a player who is in another room, so it is on this computer when they meet.
    /// </summary>
    /// <param name="skinHash">The hash of the skin, or null for the default skin.</param>
    public void Prepare(string skinHash) {
        if (skinHash != null) {
            GetFiles(skinHash);
        }
    }

    /// <summary>
    /// Use a skin that was received and checked.
    /// </summary>
    /// <param name="skinHash">The hash of the skin.</param>
    /// <param name="files">The files of the skin.</param>
    public void OnReceived(string skinHash, SkinFiles files) {
        _receivedSkins[skinHash] = files;
        ApplyAll();
    }

    /// <summary>
    /// Get the files of the skin with the given hash, and look for them if that did not happen yet.
    /// </summary>
    /// <returns>The files, or null if they are not available yet.</returns>
    private SkinFiles GetFiles(string skinHash) {
        var installedSkin = Skins.FirstOrDefault(skin => skin.Hash == skinHash);
        if (installedSkin != null) {
            return installedSkin.Files;
        }

        // It can still turn out to be in the Skins folder
        if (_isHashing) {
            return null;
        }

        if (_receivedSkins.TryGetValue(skinHash, out var receivedFiles)) {
            return receivedFiles;
        }

        _receivedSkins[skinHash] = null;
        Task.Run(() => {
            var files = SkinCache.Get(skinHash);
            ThreadUtil.RunActionOnMainThread(() => {
                if (files != null) {
                    Logger.Info($"Using the stored files of a skin: {skinHash}");
                    OnReceived(skinHash, files);
                    return;
                }

                _receivedSkins.Remove(skinHash);
                MissingEvent?.Invoke(skinHash);
            });
        });

        return null;
    }

    /// <summary>
    /// Apply the skins of all players.
    /// </summary>
    private void ApplyAll() {
        ApplyLocal();

        foreach (var pair in _playerHashes.ToList()) {
            if (pair.Key != null) {
                Apply(pair.Key, pair.Value);
            }
        }
    }

    /// <summary>
    /// Apply the skin of the local player.
    /// </summary>
    private void ApplyLocal() {
        // There is none in the main menu. The skin is applied when they enter the world
        if (HeroController.instance == null) {
            return;
        }

        StoreDefaultPlayerSkin();
        Apply(HeroController.instance.gameObject, LocalSkin == null ? null : Load(LocalSkin.Files));
    }

    /// <summary>
    /// Apply the skin with the given hash to a player object.
    /// </summary>
    private void Apply(GameObject playerObject, string skinHash) {
        var files = skinHash == null ? null : GetFiles(skinHash);
        Apply(playerObject, files == null ? null : Load(files));
    }

    /// <summary>
    /// Apply a skin to a player object. Textures that it does not have or that are not loaded yet are those of the default
    /// skin.
    /// </summary>
    private void Apply(GameObject playerObject, PlayerSkin skin) {
        if (_defaultPlayerSkin == null) {
            return;
        }

        var spriteAnimator = playerObject.GetComponent<tk2dSpriteAnimator>();
        if (spriteAnimator == null) {
            Logger.Warn("Tried to update player skin, but SpriteAnimator is null");
            return;
        }

        SetTexture(spriteAnimator, "Idle", skin?.KnightTexture, _defaultPlayerSkin.KnightTexture);
        SetTexture(spriteAnimator, "Sprint", skin?.SprintTexture, _defaultPlayerSkin.SprintTexture);
    }

    /// <summary>
    /// Set the texture that is used by the given animation and all others from the same image.
    /// </summary>
    private static void SetTexture(
        tk2dSpriteAnimator spriteAnimator,
        string clipName,
        Texture texture,
        Texture defaultTexture
    ) {
        spriteAnimator
            .GetClipByName(clipName)
            .frames[0]
            .spriteCollection
            .spriteDefinitions[0]
            .material
            .mainTexture = texture == null ? defaultTexture : texture;
    }

    /// <summary>
    /// Get the textures of a skin, and start to load them if that did not happen yet.
    /// </summary>
    private PlayerSkin Load(SkinFiles files) {
        if (!_loadedSkins.TryGetValue(files, out var skin)) {
            skin = new PlayerSkin { IsLoading = true };
            _loadedSkins[files] = skin;
            MonoBehaviourUtil.Instance.StartCoroutine(LoadTextures(files, skin));
        }

        skin.LastUse = Time.realtimeSinceStartup;
        return skin;
    }

    /// <summary>
    /// Get the knight texture of a skin if a player wears it or did so a moment ago.
    /// </summary>
    /// <returns>The texture, or null if it is not loaded.</returns>
    public Texture GetLoadedKnightTexture(SkinFiles files) =>
        _loadedSkins.TryGetValue(files, out var skin) ? skin.KnightTexture : null;

    /// <summary>
    /// Load the textures of a skin in the background.
    /// </summary>
    private IEnumerator LoadTextures(SkinFiles files, PlayerSkin skin) {
        if (files.IsBuiltIn) {
            // Others can come into the room before our own player has the normal skin
            while (_defaultPlayerSkin == null) {
                yield return null;
            }

            yield return BuiltInSkins.Create(
                _defaultPlayerSkin.KnightTexture, _knightSprites, files, texture => skin.KnightTexture = texture
            );
            yield return BuiltInSkins.Create(
                _defaultPlayerSkin.SprintTexture, _sprintSprites, files, texture => skin.SprintTexture = texture
            );
        } else {
            yield return TextureUtil.LoadFile(files.KnightPath, texture => skin.KnightTexture = texture);
        }

        if (files.SprintPath != null) {
            yield return TextureUtil.LoadFile(files.SprintPath, texture => skin.SprintTexture = texture);
        }

        skin.IsLoading = false;

        // The Skins folder can be read again in the meantime
        if (!_loadedSkins.TryGetValue(files, out var currentSkin) || currentSkin != skin) {
            skin.Destroy();
            yield break;
        }

        ApplyAll();
        UnloadUnused(MaxUnusedSkins);
    }

    /// <summary>
    /// Free the memory of skins that nobody uses.
    /// </summary>
    /// <param name="count">The number of skins to keep anyway.</param>
    private void UnloadUnused(int count) {
        var usedFiles = _playerHashes
            .Where(pair => pair.Key != null && pair.Value != null)
            .Select(pair => GetFiles(pair.Value))
            .ToList();
        usedFiles.Add(LocalSkin?.Files);

        foreach (var pair in _loadedSkins
                     .Where(pair => !pair.Value.IsLoading && !usedFiles.Contains(pair.Key))
                     .OrderByDescending(pair => pair.Value.LastUse)
                     .Skip(count)
                     .ToList()
                ) {
            pair.Value.Destroy();
            _loadedSkins.Remove(pair.Key);
        }
    }

    /// <summary>
    /// Store the default player skin from the local player, if that did not happen yet.
    /// </summary>
    private void StoreDefaultPlayerSkin() {
        if (_defaultPlayerSkin != null) {
            return;
        }

        Logger.Debug("Storing default player skin");

        var localPlayerObject = HeroController.instance.gameObject;
        var spriteAnimator = localPlayerObject.GetComponent<tk2dSpriteAnimator>();

        if (spriteAnimator == null) {
            return;
        }

        // Get the knight and sprint texture from the sprite definitions of the respective animation clips
        // in the sprite animator of the local HeroController object
        var knightTexture = spriteAnimator
            .GetClipByName("Idle")?
            .frames[0]?
            .spriteCollection
            .spriteDefinitions[0]?
            .material
            .mainTexture as Texture2D;
        var sprintTexture = spriteAnimator
            .GetClipByName("Sprint")?
            .frames[0]?
            .spriteCollection
            .spriteDefinitions[0]?
            .material
            .mainTexture as Texture2D;

        if (knightTexture == null) {
            Logger.Warn("Tried to store default player skin, but knight texture was null");
            return;
        }

        if (sprintTexture == null) {
            Logger.Warn("Tried to store default player skin, but sprint texture was null");
            return;
        }

        _defaultPlayerSkin = new PlayerSkin {
            KnightTexture = knightTexture,
            SprintTexture = sprintTexture
        };
        _knightSprites = GetSprites("Idle", knightTexture);
        _sprintSprites = GetSprites("Sprint", sprintTexture);
        return;

        tk2dSpriteDefinition[] GetSprites(string clipName, Texture texture) => spriteAnimator
            .GetClipByName(clipName)
            .frames[0]
            .spriteCollection
            .spriteDefinitions
            .Where(sprite => sprite.material && sprite.material.mainTexture == texture)
            .ToArray();
    }
}

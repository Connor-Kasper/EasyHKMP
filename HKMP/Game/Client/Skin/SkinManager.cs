// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Hkmp.Game.SkinSharing;
using Hkmp.Ui.Resources;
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
    /// The time in seconds for which they stay loaded.
    /// </summary>
    private const float MaxUnusedTime = 60f;

    /// <summary>
    /// The time in seconds between checks for skins that were not used for that long.
    /// </summary>
    private const float UnloadInterval = 5f;

    /// <summary>
    /// The animations of a built-in skin that are drawn first, because they are seen most. The one that a player is in goes
    /// before these.
    /// </summary>
    private static readonly string[] CommonClips = [
        "Idle", "Run", "Airborne", "Land", "Turn", "Dash", "Slash", "SlashAlt", "UpSlash", "DownSlash", "Double Jump",
        "Wall Slide", "Walljump", "Shadow Dash", "Recoil", "Stun", "Focus", "Sprint", "Fireball Antic", "Fireball1 Cast",
        "Fireball2 Cast", "Scream", "Quake Antic", "Quake Fall", "Quake Land", "LookUp", "LookDown", "Enter", "Exit", "Sit",
        // Those of the emotes
        "Collect Heart Piece End", "Roar Lock", "Sit Lean", "Prostrate", "Challenge Start", "Sit Fall Asleep"
    ];

    /// <summary>
    /// The starts of the names of the sprites that are drawn after those, because the nail is used a lot, and the
    /// crystal dash is too short to draw its pictures when it is used.
    /// </summary>
    private static readonly string[] CommonSprites = [
        "superdash", "dash_burst", "charge_v01", "bling0", "air_break", "slashes_effect", "up_slash_effect", "down_slash_effect"
    ];

    /// <summary>
    /// The name of the crystals that grow while our own player charges the crystal dash.
    /// </summary>
    private const string CrystalName = "SD Crystal(Clone)";

    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");

    /// <summary>
    /// The pictures of our own player.
    /// </summary>
    private tk2dSpriteCollectionData _knightCollection;

    /// <summary>
    /// The skins with textures by their files.
    /// </summary>
    private readonly Dictionary<SkinFiles, PlayerSkin> _loadedSkins = new();

    /// <summary>
    /// The hash of the skin that each object of another player should have, or null for the default skin.
    /// </summary>
    private readonly Dictionary<GameObject, string> _playerHashes = new();

    /// <summary>
    /// What each player object looks like right now, or null for the default skin. While a skin is being loaded, that is the
    /// one before it.
    /// </summary>
    private readonly Dictionary<GameObject, PlayerSkin> _shownSkins = new();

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
    /// Whether the local player got a skin since they last had the default one.
    /// </summary>
    private bool _isLocalChanged;

    /// <summary>
    /// The skin of the local player while they arrive in a dream.
    /// </summary>
    private readonly ArrivalSkin _arrivalSkin = new();

    /// <summary>
    /// Whether the hashes of the skins in the Skins folder are still being calculated.
    /// </summary>
    private bool _isHashing;

    /// <summary>
    /// Whether unused skins are looked for again after a while, because there are some.
    /// </summary>
    private bool _isUnloading;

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
    /// Event for when only the spells of a skin are not on this computer, with their hash and that of the skin.
    /// </summary>
    public event Action<string, string> SpellsMissingEvent;

    /// <summary>
    /// Initialize the skin manager by finding all the skins and registering hooks. These stay, because the local player can
    /// wear a skin without being in a multiplayer game.
    /// </summary>
    public void Initialize() {
        try {
            FindSkins();

            // Only when the local player object is created can we retrieve the default materials from it,
            // so we register this on HeroController Start
            CustomHooks.HeroControllerStartAction += HeroControllerOnStart;
            On.tk2dSprite.Awake += OnSpriteAwake;
            _arrivalSkin.RegisterHooks();
        } catch (Exception e) {
            Logger.Error($"Could not initialize skins:\n{e}");
        }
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
        _shownSkins.Clear();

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
        List<InstalledSkin> skins;
        List<string> problems;
        try {
            skins = SkinLoader.FindSkins(out problems);
            Skins = [..BuiltInSkins.Skins, ..skins];
        } catch (Exception e) {
            Logger.Error($"Could not load skins:\n{e}");
            Skins = [];
            _lastFound = [];
            Problems = ["Skins could not be loaded"];
            _isHashing = false;
            return;
        }

        _lastFound = skins;
        Problems = problems;
        _isHashing = true;

        Task.Run(() => {
            var hashes = new List<string>();
            var hashProblems = new List<string>();

            foreach (var skin in skins) {
                string problem;
                if (skin.Files.SpellPaths != null) {
                    skin.Files.SpellsHash = ReadSpells(skin.Files.SpellPaths, out problem)?.Hash;
                    if (problem != null) {
                        Logger.Warn($"The spells of skin '{skin.Name}' can't be sent: {problem}");
                        hashProblems.Add($"Friends can't see the spells of '{skin.Name}': {problem}");
                    }
                }

                var hash = ReadPackage(skin.Files, out problem)?.Hash;
                if (hash == null) {
                    Logger.Warn($"Skin '{skin.Name}' can't be sent: {problem}");
                    hash = GetNotSentHash(skin.Files);
                    hashProblems.Add(hash == null
                        ? $"Other players can't see '{skin.Name}': {problem}"
                        : $"Friends need '{skin.Name}' too to see it: {problem}"
                    );
                }

                hashes.Add(hash);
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
                files.SpellsHash,
                out problem
            );
        } catch (Exception e) {
            problem = $"it can't be read ({e.Message})";
            return null;
        }
    }

    /// <summary>
    /// Read the textures for spells in the form in which they are sent. Should not be called on the main thread.
    /// </summary>
    /// <param name="paths">The <see cref="SkinFiles.SpellPaths"/>.</param>
    /// <param name="problem">Why they can't be sent, or null.</param>
    /// <returns>The package, or null if they can't be sent.</returns>
    public static SkinSpells ReadSpells(string[] paths, out string problem) {
        try {
            return SkinSpells.Create(
                paths.Select(path => path == null ? null : File.ReadAllBytes(path)).ToArray(), out problem
            );
        } catch (Exception e) {
            problem = $"they can't be read ({e.Message})";
            return null;
        }
    }

    /// <summary>
    /// Get the hash of a skin that can't be sent, with which others who have the same files recognize it.
    /// </summary>
    /// <returns>The hash, or null if the files can't be read.</returns>
    private static string GetNotSentHash(SkinFiles files) {
        try {
            var hashes = SkinPackage.GetHash(File.ReadAllBytes(files.KnightPath)) +
                         (files.SprintPath == null ? "" : SkinPackage.GetHash(File.ReadAllBytes(files.SprintPath)));
            return SkinHash.ToNotSent(SkinPackage.GetHash(Encoding.ASCII.GetBytes(hashes)));
        } catch (Exception e) {
            Logger.Warn($"Could not read the files of a skin: {e.Message}");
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
    /// Callback method for when something that is drawn appears. The nail arts of some bosses, such as Oro and Mato, use the
    /// pictures of the knight, so they would get the colors of our own skin. Let them keep the normal texture.
    /// </summary>
    private void OnSpriteAwake(On.tk2dSprite.orig_Awake orig, tk2dSprite self) {
        orig(self);

        if (self.name == CrystalName) {
            self.gameObject.AddComponent<DashCrystal>();
            return;
        }

        if (SpellLook.IsOwnUsed && self.Collection && self.Collection.name.StartsWith("Spell Effects") &&
            self.GetComponentsInParent<HealthManager>(true).Length > 0) {
            SpellLook.KeepNormal(self);
            return;
        }

        if (_knightCollection == null || self.Collection != _knightCollection ||
            self.GetComponentsInParent<HealthManager>(true).Length == 0) {
            return;
        }

        var properties = new MaterialPropertyBlock();
        properties.SetTexture(MainTexture, _defaultPlayerSkin.KnightTexture);
        self.GetComponent<Renderer>().SetPropertyBlock(properties);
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

            // Another player can get the object, and has the default skin until theirs is loaded
            Apply(playerObject, (PlayerSkin) null);
            _shownSkins.Remove(playerObject);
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
        ResetOthers();
    }

    /// <summary>
    /// Reset all other players to the default skin.
    /// </summary>
    public void ResetOthers() {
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
    /// Use the spells of a received skin that were received and checked.
    /// </summary>
    /// <param name="skinHash">The hash of the skin.</param>
    /// <param name="paths">The <see cref="SkinFiles.SpellPaths"/>.</param>
    public void OnSpellsReceived(string skinHash, string[] paths) {
        if (_receivedSkins.TryGetValue(skinHash, out var files) && files != null) {
            files.SpellPaths = paths;
            ApplyAll();
        }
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

        // It can still turn out to be in the Skins folder. If it can't be sent, that is the only way to get it
        if (_isHashing || !SkinHash.CanBeSent(skinHash)) {
            return null;
        }

        if (_receivedSkins.TryGetValue(skinHash, out var receivedFiles)) {
            if (receivedFiles is { SpellsHash: not null, SpellPaths: null }) {
                SpellsMissingEvent?.Invoke(receivedFiles.SpellsHash, skinHash);
            }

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
        _arrivalSkin.SetSkin(LocalSkin?.Files);

        // There is none in the main menu. The skin is applied when they enter the world
        if (HeroController.instance == null) {
            return;
        }

        StoreDefaultPlayerSkin();
        OwnMasks.SetLook(BuiltInSkins.GetMaskLook(LocalSkin?.Hash));
        HudSkin.SetSkin(LocalSkin?.Files);

        // Another mod can have changed the knight of a player who doesn't use our skins
        var playerObject = HeroController.instance.gameObject;
        if (LocalSkin == null && !_isLocalChanged) {
            _shownSkins[playerObject] = null;
            return;
        }

        _isLocalChanged = LocalSkin != null;
        Apply(playerObject, LocalSkin == null ? null : Load(LocalSkin.Files));
    }

    /// <summary>
    /// Apply the skin with the given hash to a player object.
    /// </summary>
    private void Apply(GameObject playerObject, string skinHash) {
        var files = skinHash == null ? null : GetFiles(skinHash);
        Apply(playerObject, files == null ? null : Load(files));
    }

    /// <summary>
    /// Apply a skin to a player object. If it is not loaded yet, they keep what they have until then. Textures that the skin
    /// does not have are those of the default skin.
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

        if (skin is { IsLoading: true }) {
            if (_shownSkins.ContainsKey(playerObject)) {
                return;
            }

            // It can still have a texture that is no longer loaded
            skin = null;
        }

        _shownSkins[playerObject] = skin;
        DashLook.Set(playerObject, skin?.Dash);
        SetTexture(spriteAnimator, "Idle", skin?.KnightTexture, _defaultPlayerSkin.KnightTexture);
        SetTexture(spriteAnimator, "Sprint", skin?.SprintTexture, _defaultPlayerSkin.SprintTexture);
        SpellLook.Set(playerObject, skin?.SpellTextures);

        // These are only loaded once someone wears the skin, and after the knight can be seen
        if (skin is { AreSpellsRequested: false, Files.SpellPaths: not null }) {
            skin.AreSpellsRequested = true;
            MonoBehaviourUtil.Instance.StartCoroutine(LoadSpells(skin));
        }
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
    /// <param name="files">The files of the skin.</param>
    /// <param name="knightTexture">The knight texture if it is loaded already, or null.</param>
    private PlayerSkin Load(SkinFiles files, Texture knightTexture = null) {
        // The system can throw away textures that were drawn
        if (_loadedSkins.TryGetValue(files, out var skin) && skin.KnightTexture is RenderTexture texture &&
            !texture.IsCreated()) {
            _loadedSkins.Remove(files);
            foreach (var pair in _shownSkins.Where(pair => pair.Value == skin).ToList()) {
                _shownSkins.Remove(pair.Key);
            }

            skin.Destroy();
            skin = null;
        }

        if (skin == null) {
            skin = new PlayerSkin { Files = files, IsLoading = true, KnightTexture = knightTexture };
            _loadedSkins[files] = skin;
            MonoBehaviourUtil.Instance.StartCoroutine(LoadTextures(files, skin));
        }

        skin.LastUse = Time.realtimeSinceStartup;
        return skin;
    }

    /// <summary>
    /// Load a skin that the player probably chooses next, so they have it at once.
    /// </summary>
    /// <param name="files">The files of the skin.</param>
    /// <param name="knightTexture">The knight texture if it is loaded already, or null.</param>
    /// <returns>Whether the skin was not loaded yet. Only then, the given texture is used.</returns>
    public bool Preload(SkinFiles files, Texture knightTexture = null) {
        if (_defaultPlayerSkin == null || _loadedSkins.ContainsKey(files)) {
            return false;
        }

        Load(files, knightTexture);
        return true;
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
            yield return DrawTextures(files, skin);
            yield break;
        }

        if (!skin.KnightTexture) {
            yield return TextureUtil.LoadFile(files.KnightPath, texture => skin.KnightTexture = texture);
        }

        if (files.SprintPath != null) {
            yield return TextureUtil.LoadFile(files.SprintPath, texture => skin.SprintTexture = texture);
        }

        OnLoaded(files, skin);
    }

    /// <summary>
    /// Load the textures for spells of a skin in the background.
    /// </summary>
    private IEnumerator LoadSpells(PlayerSkin skin) {
        var paths = skin.Files.SpellPaths;
        var textures = new Texture[paths.Length];
        for (var i = 0; i < paths.Length; i++) {
            if (paths[i] != null) {
                var index = i;
                yield return TextureUtil.LoadFile(paths[i], texture => textures[index] = texture);
            }
        }

        skin.SpellTextures = textures;
        if (skin.IsDestroyed) {
            skin.Destroy();
            yield break;
        }

        ApplyAll();
    }

    /// <summary>
    /// Draw the textures of a built-in skin. It counts as loaded once there is enough for what the players do right now.
    /// </summary>
    private IEnumerator DrawTextures(SkinFiles files, PlayerSkin skin) {
        // Others can come into the room before our own player has the normal skin
        while (_defaultPlayerSkin == null || HeroController.instance == null) {
            if (skin.IsDestroyed) {
                yield break;
            }

            yield return null;
        }

        var knight = new SkinDrawing(_defaultPlayerSkin.KnightTexture, _knightSprites, files);
        var sprint = new SkinDrawing(_defaultPlayerSkin.SprintTexture, _sprintSprites, files);
        skin.Drawings = [knight, sprint];
        if (files.Design != null) {
            skin.Dash = new DashLook(files.Design.Dash);
        }

        var ownAnimator = HeroController.instance.GetComponent<tk2dSpriteAnimator>();
        var idleClip = ownAnimator.GetClipByName("Idle");
        foreach (var name in CommonSprites) {
            knight.Prefer(name);
        }

        foreach (var name in CommonClips.Reverse()) {
            Prefer(ownAnimator.GetClipByName(name));
        }

        // These don't change
        var hash = Skins.FirstOrDefault(other => other.Files == files)?.Hash;

        while (!skin.IsDestroyed && !(knight.IsComplete && sprint.IsComplete)) {
            var clips = GetCurrentClips(files, hash);
            foreach (var clip in clips) {
                knight.PreferNow(clip);
                sprint.PreferNow(clip);
            }

            // If nobody wears it yet, the rest can wait
            if (skin.IsLoading || clips.Count > 0) {
                knight.Update();
                sprint.Update();
            }

            if (skin.IsLoading && skin.Dash is null or { IsReady: true } && clips.Append(idleClip).All(clip => knight.IsDrawn(clip) && sprint.IsDrawn(clip))) {
                skin.KnightTexture = knight.Texture;
                skin.SprintTexture = sprint.Texture;
                OnLoaded(files, skin);
            }

            yield return null;
        }

        knight.DestroyUsedTextures();
        sprint.DestroyUsedTextures();
        yield break;

        void Prefer(tk2dSpriteAnimationClip clip) {
            knight.Prefer(clip);
            sprint.Prefer(clip);
        }
    }

    /// <summary>
    /// Get the animations that the players with the given skin are in.
    /// </summary>
    /// <param name="files">The files of the skin.</param>
    /// <param name="hash">Its hash.</param>
    private List<tk2dSpriteAnimationClip> GetCurrentClips(SkinFiles files, string hash) {
        var clips = new List<tk2dSpriteAnimationClip>();
        if (LocalSkin?.Files == files && HeroController.instance != null) {
            Add(HeroController.instance.gameObject);
        }

        foreach (var pair in _playerHashes) {
            if (pair.Value != null && pair.Value == hash && pair.Key != null) {
                Add(pair.Key);
            }
        }

        return clips;

        void Add(GameObject playerObject) {
            var animator = playerObject.GetComponent<tk2dSpriteAnimator>();
            if (animator != null && animator.CurrentClip != null) {
                clips.Add(animator.CurrentClip);
            }
        }
    }

    /// <summary>
    /// Show a skin whose textures can be used now.
    /// </summary>
    private void OnLoaded(SkinFiles files, PlayerSkin skin) {
        skin.IsLoading = false;

        // The Skins folder can be read again in the meantime
        if (!_loadedSkins.TryGetValue(files, out var currentSkin) || currentSkin != skin) {
            skin.Destroy();
            return;
        }

        ApplyAll();
        UnloadUnused(MaxUnusedSkins);
    }

    /// <summary>
    /// Free the memory of skins that nobody uses.
    /// </summary>
    /// <param name="count">The number of skins to keep for a while anyway.</param>
    private void UnloadUnused(int count) {
        foreach (var destroyedObject in _shownSkins.Keys.Where(other => other == null).ToList()) {
            _shownSkins.Remove(destroyedObject);
        }

        var usedFiles = _playerHashes
            .Where(pair => pair.Key != null && pair.Value != null)
            .Select(pair => GetFiles(pair.Value))
            .ToList();
        usedFiles.Add(LocalSkin?.Files);

        var time = Time.realtimeSinceStartup;
        var unused = new List<KeyValuePair<SkinFiles, PlayerSkin>>();
        foreach (var pair in _loadedSkins) {
            if (usedFiles.Contains(pair.Key) || _shownSkins.ContainsValue(pair.Value)) {
                pair.Value.LastUse = time;
            } else if (!pair.Value.IsLoading) {
                unused.Add(pair);
            }
        }

        var numKept = 0;
        foreach (var pair in unused.OrderByDescending(pair => pair.Value.LastUse)) {
            if (numKept < count && time - pair.Value.LastUse < MaxUnusedTime) {
                numKept++;
                continue;
            }

            pair.Value.Destroy();
            _loadedSkins.Remove(pair.Key);
        }

        if (numKept > 0 && !_isUnloading) {
            _isUnloading = true;
            MonoBehaviourUtil.Instance.StartCoroutine(UnloadLater());
        }
    }

    /// <summary>
    /// Look again for unused skins after a moment.
    /// </summary>
    private IEnumerator UnloadLater() {
        yield return new WaitForSecondsRealtime(UnloadInterval);
        _isUnloading = false;
        UnloadUnused(MaxUnusedSkins);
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
        _knightCollection = spriteAnimator.GetClipByName("Idle").frames[0].spriteCollection;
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

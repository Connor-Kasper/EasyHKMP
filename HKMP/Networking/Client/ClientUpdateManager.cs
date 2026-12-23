// Modified 2026-12 for Easy HKMP. See FORK_CHANGES.md.
using Hkmp.Animation;
using Hkmp.Game;
using Hkmp.Game.Client.Entity;
using Hkmp.Game.Settings;
using Hkmp.Math;
using Hkmp.Networking.Packet.Data;
using Hkmp.Networking.Packet.Update;

namespace Hkmp.Networking.Client;

/// <summary>
/// Specialization of <see cref="UdpUpdateManager{TOutgoing,TPacketId}"/> for client to server packet sending.
/// </summary>
internal class ClientUpdateManager : UdpUpdateManager<ServerUpdatePacket, ServerUpdatePacketId> {
    /// <inheritdoc />
    public override void ResendReliableData(ServerUpdatePacket lostPacket) {
        lock (Lock) {
            CurrentUpdatePacket.SetLostReliableData(lostPacket);
        }
    }

    /// <summary>
    /// Find an existing or create a new PlayerUpdate instance in the current update packet.
    /// </summary>
    /// <returns>The existing or new PlayerUpdate instance.</returns>
    private PlayerUpdate FindOrCreatePlayerUpdate() {
        if (!CurrentUpdatePacket.TryGetSendingPacketData(
                ServerUpdatePacketId.PlayerUpdate,
                out var packetData)) {
            packetData = new PlayerUpdate();
            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerUpdate, packetData);
        }

        return (PlayerUpdate) packetData;
    }

    /// <summary>
    /// Set slice data in the current packet.
    /// </summary>
    /// <param name="chunkId">The ID of the chunk the slice belongs to.</param>
    /// <param name="sliceId">The ID of the slice within the chunk.</param>
    /// <param name="numSlices">The number of slices in the chunk.</param>
    /// <param name="data">The raw data in the slice as a byte array.</param>
    public void SetSliceData(byte chunkId, byte sliceId, byte numSlices, byte[] data) {
        lock (Lock) {
            var sliceData = new SliceData {
                ChunkId = chunkId,
                SliceId = sliceId,
                NumSlices = numSlices,
                Data = data
            };

            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.Slice, sliceData);
        }
    }

    /// <summary>
    /// Set slice acknowledgement data in the current packet.
    /// </summary>
    /// <param name="chunkId">The ID of the chunk the slice belongs to.</param>
    /// <param name="numSlices">The number of slices in the chunk.</param>
    /// <param name="acked">A boolean array containing whether a certain slice in the chunk was acknowledged.</param>
    public void SetSliceAckData(byte chunkId, ushort numSlices, bool[] acked) {
        lock (Lock) {
            var sliceAckData = new SliceAckData {
                ChunkId = chunkId,
                NumSlices = numSlices,
                Acked = acked
            };

            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.SliceAck, sliceAckData);
        }
    }

    /// <summary>
    /// Update the player position in the current packet.
    /// </summary>
    /// <param name="position">Vector2 representing the new position.</param>
    public void UpdatePlayerPosition(Vector2 position) {
        lock (Lock) {
            var playerUpdate = FindOrCreatePlayerUpdate();
            playerUpdate.UpdateTypes.Add(PlayerUpdateType.Position);
            playerUpdate.Position = position;
        }
    }

    /// <summary>
    /// Update the player scale in the current packet.
    /// </summary>
    /// <param name="scale">The boolean scale.</param>
    public void UpdatePlayerScale(bool scale) {
        lock (Lock) {
            var playerUpdate = FindOrCreatePlayerUpdate();
            playerUpdate.UpdateTypes.Add(PlayerUpdateType.Scale);
            playerUpdate.Scale = scale;
        }
    }

    /// <summary>
    /// Update the player map position in the current packet.
    /// </summary>
    /// <param name="mapPosition">Vector2 representing the new map position.</param>
    public void UpdatePlayerMapPosition(Vector2 mapPosition) {
        lock (Lock) {
            var playerUpdate = FindOrCreatePlayerUpdate();
            playerUpdate.UpdateTypes.Add(PlayerUpdateType.MapPosition);
            playerUpdate.MapPosition = mapPosition;
        }
    }

    /// <summary>
    /// Update whether the player has a map icon.
    /// </summary>
    /// <param name="hasIcon">Whether the player has a map icon.</param>
    public void UpdatePlayerMapIcon(bool hasIcon) {
        lock (Lock) {
            if (!CurrentUpdatePacket.TryGetSendingPacketData(
                    ServerUpdatePacketId.PlayerMapUpdate,
                    out var packetData
                )) {
                packetData = new PlayerMapUpdate();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerMapUpdate, packetData);
            }

            ((PlayerMapUpdate) packetData).HasIcon = hasIcon;
        }
    }

    /// <summary>
    /// Update the player animation in the current packet.
    /// </summary>
    /// <param name="clip">The animation clip.</param>
    /// <param name="frame">The frame of the animation.</param>
    /// <param name="effectInfo">Boolean array of effect info.</param>
    public void UpdatePlayerAnimation(AnimationClip clip, int frame = 0, bool[] effectInfo = null) {
        lock (Lock) {
            var playerUpdate = FindOrCreatePlayerUpdate();
            playerUpdate.UpdateTypes.Add(PlayerUpdateType.Animation);

            // Create a new animation info instance
            var animationInfo = new AnimationInfo {
                ClipId = (ushort) clip,
                Frame = (byte) frame,
                EffectInfo = effectInfo
            };

            // And add it to the list of animation info instances
            playerUpdate.AnimationInfos.Add(animationInfo);
        }
    }
    
    /// <summary>
    /// Set entity spawn data for an entity that spawned later in the scene.
    /// </summary>
    /// <param name="id">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="spawningType">The type of the entity that spawned the new entity.</param>
    /// <param name="spawnedType">The type of the entity that was spawned.</param>
    public void SetEntitySpawn(ushort id, ushort scene, EntityType spawningType, EntityType spawnedType) {
        lock (Lock) {
            PacketDataCollection<EntitySpawn> entitySpawnCollection;

            // Check if there is an existing data collection or create one if not
            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.EntitySpawn, out var packetData)) {
                entitySpawnCollection = (PacketDataCollection<EntitySpawn>) packetData;
            } else {
                entitySpawnCollection = new PacketDataCollection<EntitySpawn>();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.EntitySpawn, entitySpawnCollection);
            }
                
            entitySpawnCollection.DataInstances.Add(new EntitySpawn {
                Id = id,
                Scene = scene,
                SpawningType = spawningType,
                SpawnedType = spawnedType
            });
        }
    }

    /// <summary>
    /// Find an existing or create a new EntityUpdate instance in the current update packet.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <typeparam name="T">The type of the entity update. Either <see cref="EntityUpdate"/> or
    /// <see cref="ReliableEntityUpdate"/>.</typeparam>
    /// <returns>The existing or new EntityUpdate instance.</returns>
    private T FindOrCreateEntityUpdate<T>(ushort entityId, ushort scene) where T : BaseEntityUpdate, new() {
        var entityUpdate = default(T);
        PacketDataCollection<T> entityUpdateCollection;

        var packetId = typeof(T) == typeof(EntityUpdate) 
            ? ServerUpdatePacketId.EntityUpdate 
            : ServerUpdatePacketId.ReliableEntityUpdate;

        // First check whether there actually exists entity data at all
        if (CurrentUpdatePacket.TryGetSendingPacketData(
                packetId,
                out var packetData
        )) {
            // And if there exists data already, try to find a match for the entity type and id
            entityUpdateCollection = (PacketDataCollection<T>) packetData;
            foreach (var existingPacketData in entityUpdateCollection.DataInstances) {
                var existingEntityUpdate = (T) existingPacketData;
                if (existingEntityUpdate.Id == entityId && existingEntityUpdate.Scene == scene) {
                    entityUpdate = existingEntityUpdate;
                    break;
                }
            }
        } else {
            // If no data exists yet, we instantiate the data collection class and put it at the respective key
            entityUpdateCollection = new PacketDataCollection<T>();
            CurrentUpdatePacket.SetSendingPacketData(packetId, entityUpdateCollection);
        }

        // If no existing instance was found, create one and add it to the (newly created) collection
        if (entityUpdate == null) {
            if (typeof(T) == typeof(EntityUpdate)) {
                entityUpdate = (T) (object) new EntityUpdate {
                    Id = entityId,
                    Scene = scene
                };
            } else {
                entityUpdate = (T) (object) new ReliableEntityUpdate {
                    Id = entityId,
                    Scene = scene
                };
            }


            entityUpdateCollection.DataInstances.Add(entityUpdate);
        }

        return entityUpdate;
    }

    /// <summary>
    /// Update an entity's position in the current packet.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="position">The new position of the entity.</param>
    public void UpdateEntityPosition(ushort entityId, ushort scene, Vector2 position) {
        lock (Lock) {
            var entityUpdate = FindOrCreateEntityUpdate<EntityUpdate>(entityId, scene);

            entityUpdate.UpdateTypes.Add(EntityUpdateType.Position);
            entityUpdate.Position = position;
        }
    }

    /// <summary>
    /// Update an entity's scale in the current packet.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="scale">The scale data of the entity.</param>
    public void UpdateEntityScale(ushort entityId, ushort scene, EntityUpdate.ScaleData scale) {
        lock (Lock) {
            var entityUpdate = FindOrCreateEntityUpdate<EntityUpdate>(entityId, scene);

            // An earlier change of this packet, such as a flip, must not be lost
            if (entityUpdate.UpdateTypes.Contains(EntityUpdateType.Scale)) {
                var merged = new EntityUpdate.ScaleData { origin = true };
                merged.Merge(entityUpdate.Scale);
                merged.Merge(scale);
                scale = merged;
            }

            entityUpdate.UpdateTypes.Add(EntityUpdateType.Scale);
            entityUpdate.Scale = scale;
        }
    }

    /// <summary>
    /// Update an entity's animation ID in the current packet.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="animationId">The new animation ID of the entity.</param>
    /// <param name="animationWrapMode">The wrap mode of the animation of the entity.</param>
    /// <param name="animationFrame">The frame of the animation that the entity started or stopped on.</param>
    public void UpdateEntityAnimation(
        ushort entityId,
        ushort scene,
        byte animationId,
        byte animationWrapMode,
        byte animationFrame
    ) {
        lock (Lock) {
            var entityUpdate = FindOrCreateEntityUpdate<EntityUpdate>(entityId, scene);

            entityUpdate.UpdateTypes.Add(EntityUpdateType.Animation);
            entityUpdate.AnimationId = animationId;
            entityUpdate.AnimationWrapMode = animationWrapMode;
            entityUpdate.AnimationFrame = animationFrame;
        }
    }
    
    /// <summary>
    /// Update whether an entity is active or not.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="isActive">Whether the entity is active or not.</param>
    public void UpdateEntityIsActive(ushort entityId, ushort scene, bool isActive) {
        lock (Lock) {
            var entityUpdate = FindOrCreateEntityUpdate<ReliableEntityUpdate>(entityId, scene);

            entityUpdate.UpdateTypes.Add(EntityUpdateType.Active);
            entityUpdate.IsActive = isActive;
        }
    }
    
    /// <summary>
    /// Add data to an entity's update in the current packet.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="data">The entity network data to add.</param>
    public void AddEntityData(ushort entityId, ushort scene, EntityNetworkData data) {
        lock (Lock) {
            var entityUpdate = FindOrCreateEntityUpdate<ReliableEntityUpdate>(entityId, scene);

            entityUpdate.UpdateTypes.Add(EntityUpdateType.Data);
            entityUpdate.GenericData.Add(data);
        }
    }

    /// <summary>
    /// Add host entity FSM data to the current packet.
    /// </summary>
    /// <param name="entityId">The ID of the entity.</param>
    /// <param name="scene">The tag of the scene that the entity belongs to.</param>
    /// <param name="fsmIndex">The index of the FSM of the entity.</param>
    /// <param name="data">The host FSM data to add.</param>
    public void AddEntityHostFsmData(ushort entityId, ushort scene, byte fsmIndex, EntityHostFsmData data) {
        lock (Lock) {
            var entityUpdate = FindOrCreateEntityUpdate<ReliableEntityUpdate>(entityId, scene);

            entityUpdate.UpdateTypes.Add(EntityUpdateType.HostFsm);

            if (entityUpdate.HostFsmData.TryGetValue(fsmIndex, out var existingData)) {
                existingData.MergeData(data);
            } else {
                entityUpdate.HostFsmData.Add(fsmIndex, data);
            }
        }
    }

    /// <summary>
    /// Set that the player has disconnected in the current packet.
    /// </summary>
    public void SetPlayerDisconnect() {
        lock (Lock) {
            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerDisconnect, new EmptyData());
        }
    }

    /// <summary>
    /// Set enter scene data in the current packet.
    /// </summary>
    /// <param name="sceneName">The name of the entered scene.</param>
    /// <param name="visit">The number of the visit to the scene.</param>
    /// <param name="position">The position of the player.</param>
    /// <param name="scale">The scale of the player.</param>
    /// <param name="animationClipId">The animation clip ID of the player.</param>
    public void SetEnterSceneData(
        string sceneName,
        ushort visit,
        Vector2 position,
        bool scale,
        ushort animationClipId
    ) {
        lock (Lock) {
            CurrentUpdatePacket.SetSendingPacketData(
                ServerUpdatePacketId.PlayerEnterScene,
                new ServerPlayerEnterScene {
                    NewSceneName = sceneName,
                    Visit = visit,
                    Position = position,
                    Scale = scale,
                    AnimationClipId = animationClipId
                }
            );
        }
    }

    /// <summary>
    /// Set that the player has left the given scene in the current packet.
    /// </summary>
    /// <param name="sceneName">The name of the scene that the player left.</param>
    /// <param name="visit">The number of the visit to the scene.</param>
    public void SetLeftScene(string sceneName, ushort visit) {
        lock (Lock) {
            CurrentUpdatePacket.SetSendingPacketData(
                ServerUpdatePacketId.PlayerLeaveScene, 
                new ServerPlayerLeaveScene {
                    SceneName = sceneName,
                    Visit = visit
                }
            );
        }
    }

    /// <summary>
    /// Set that the player has died in the current packet.
    /// </summary>
    public void SetDeath() {
        lock (Lock) {
            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerDeath, new ReliableEmptyData());
        }
    }

    /// <summary>
    /// Set a chat message in the current packet.
    /// </summary>
    /// <param name="message">The string message.</param>
    public void SetChatMessage(string message) {
        lock (Lock) {
            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.ChatMessage, new ChatMessage {
                Message = message
            });
        }
    }

    /// <summary>
    /// Add a room event to the current packet.
    /// </summary>
    /// <param name="roomEvent">The event to send.</param>
    public void AddRoomEvent(RoomEvent roomEvent) {
        lock (Lock) {
            PacketDataCollection<RoomEvent> collection;

            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.RoomEvent, out var packetData)) {
                collection = (PacketDataCollection<RoomEvent>) packetData;
            } else {
                collection = new PacketDataCollection<RoomEvent>();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.RoomEvent, collection);
            }

            collection.DataInstances.Add(roomEvent);
        }
    }

    /// <summary>
    /// Add how many masks a player has to the current packet.
    /// </summary>
    public void AddPlayerHealth(PlayerHealth health) {
        lock (Lock) {
            PacketDataCollection<PlayerHealth> collection;

            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.PlayerHealth, out var packetData)) {
                collection = (PacketDataCollection<PlayerHealth>) packetData;
            } else {
                collection = new PacketDataCollection<PlayerHealth>();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerHealth, collection);
            }

            collection.DataInstances.Add(health);
        }
    }

    /// <summary>
    /// Add an emote of a player to the current packet.
    /// </summary>
    public void AddPlayerEmote(PlayerEmote emote) {
        lock (Lock) {
            PacketDataCollection<PlayerEmote> collection;

            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.PlayerEmote, out var packetData)) {
                collection = (PacketDataCollection<PlayerEmote>) packetData;
            } else {
                collection = new PacketDataCollection<PlayerEmote>();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerEmote, collection);
            }

            collection.DataInstances.Add(emote);
        }
    }

    /// <summary>
    /// Add where a player is in a pantheon to the current packet.
    /// </summary>
    /// <param name="progress">The progress of the player.</param>
    public void AddPantheonProgress(PantheonProgress progress) {
        lock (Lock) {
            PacketDataCollection<PantheonProgress> collection;

            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.PantheonProgress, out var packetData)) {
                collection = (PacketDataCollection<PantheonProgress>) packetData;
            } else {
                collection = new PacketDataCollection<PantheonProgress>();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PantheonProgress, collection);
            }

            collection.DataInstances.Add(progress);
        }
    }

    /// <summary>
    /// Set save update data.
    /// </summary>
    /// <param name="index">The index of the save data entry.</param>
    /// <param name="value">The array of bytes that represents the changed value.</param>
    public void SetSaveUpdate(ushort index, byte[] value) {
        lock (Lock) {
            PacketDataCollection<SaveUpdate> saveUpdateCollection;

            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.SaveUpdate, out var packetData)) {
                saveUpdateCollection = (PacketDataCollection<SaveUpdate>) packetData;
            } else {
                saveUpdateCollection = new PacketDataCollection<SaveUpdate>();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.SaveUpdate, saveUpdateCollection);
            }
            
            saveUpdateCollection.DataInstances.Add(new SaveUpdate {
                SaveDataIndex = index,
                Value = value
            });
        }
    }

    /// <summary>
    /// Set server settings update.
    /// </summary>
    /// <param name="serverSettings">The server settings instance that contains the updated values.</param>
    public void SetServerSettingsUpdate(ServerSettings serverSettings) {
        lock (Lock) {
            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.ServerSettings, new ServerSettingsUpdate {
                ServerSettings = serverSettings
            });
        }
    }
    
    /// <summary>
    /// Add a player setting update to the current packet.
    /// </summary>
    /// <param name="team">The team that the player would like to switch to, or null, if the team does not need to be
    /// updated.</param>
    /// <param name="skinId">The ID of the skin that the player would like to switch to, or null, if the skin does not
    /// need to be updated.</param>
    /// <param name="skinHash">The hash of the skin, or null if it has none.</param>
    public void AddPlayerSettingUpdate(Team? team = null, byte? skinId = null, string skinHash = null) {
        if (!team.HasValue && !skinId.HasValue) {
            return;
        }
        
        lock (Lock) {
            if (!CurrentUpdatePacket.TryGetSendingPacketData(
                    ServerUpdatePacketId.PlayerSetting,
                    out var packetData
                )) {
                packetData = new ServerPlayerSettingUpdate();
                CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.PlayerSetting, packetData);
            }

            var playerSettingUpdate = (ServerPlayerSettingUpdate) packetData;

            if (team.HasValue) {
                playerSettingUpdate.UpdateTypes.Add(PlayerSettingUpdateType.Team);
                playerSettingUpdate.Team = team.Value;
            }

            if (skinId.HasValue) {
                playerSettingUpdate.UpdateTypes.Add(PlayerSettingUpdateType.Skin);
                playerSettingUpdate.SkinId = skinId.Value;
                playerSettingUpdate.SkinHash = skinHash;
            }
        }
    }

    /// <summary>
    /// Ask for pieces of a skin.
    /// </summary>
    /// <param name="request">The pieces to ask for.</param>
    public void AddSkinRequest(SkinRequest request) {
        lock (Lock) {
            if (CurrentUpdatePacket.TryGetSendingPacketData(ServerUpdatePacketId.SkinRequest, out var packetData) &&
                packetData is SkinRequest current && current.Hash == request.Hash) {
                current.Indices.AddRange(request.Indices);
                return;
            }

            CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.SkinRequest, request);
        }
    }

    /// <inheritdoc />
    protected override void SetSkinChunks(PacketDataCollection<SkinChunk> chunks) {
        CurrentUpdatePacket.SetSendingPacketData(ServerUpdatePacketId.SkinChunk, chunks);
    }
}

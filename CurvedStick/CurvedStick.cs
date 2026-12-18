using HarmonyLib;
using oomtm450PuckMod_CurvedStick.Configs;
using oomtm450PuckMod_CurvedStick.SystemFunc;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Unity.Netcode;
using UnityEngine;

namespace oomtm450PuckMod_CurvedStick {
    /// <summary>
    /// Class containing the main code for the CurvedStick patch.
    /// </summary>
    public class CurvedStick : IPuckPlugin {
        #region Constants
        /// <summary>
        /// Const string, version of the mod.
        /// </summary>
        private const string MOD_VERSION = "0.4.2";

        /// <summary>
        /// List of string, last released versions of the mod.
        /// </summary>
        private static readonly ReadOnlyCollection<string> OLD_MOD_VERSIONS = new ReadOnlyCollection<string>(new List<string> {
            "0.1.0",
            "0.2.0",
            "0.2.1",
            "0.3.0",
            "0.3.1",
            "0.3.2",
            "0.3.3",
            "0.3.4",
            "0.3.4a",
            "0.3.5",
            "0.3.6",
            "0.3.6a",
            "0.4.0",
            "0.4.1",
        });

        private const string ASK_SERVER_FOR_DATA = Constants.MOD_NAME + "ASKDATA";

        private static string HELP_MESSAGE { get; } = $"Curve stick commands:\n<b>/curve</b> - Adjust all curve values heel, middle, toe and tip ({Configs.ClientConfig.HEEL_MIN}-{Configs.ClientConfig.HEEL_MAX} {Configs.ClientConfig.MIDDLE_MIN}-{Configs.ClientConfig.MIDDLE_MAX} {Configs.ClientConfig.TOE_MIN}-{Configs.ClientConfig.TOE_MAX} {Configs.ClientConfig.TIP_MIN}-{Configs.ClientConfig.TIP_MAX})\n<b>/resetcurve</b> - Reset all curve values\n<b>/heelcurve</b> - Adjust the curve on the heel ({Configs.ClientConfig.HEEL_MIN}-{Configs.ClientConfig.HEEL_MAX})\n<b>/middlecurve</b> - Adjust the curve on the middle ({Configs.ClientConfig.MIDDLE_MIN}-{Configs.ClientConfig.MIDDLE_MAX})\n<b>/toecurve</b> - Adjust the curve on the toe ({Configs.ClientConfig.TOE_MIN}-{Configs.ClientConfig.TOE_MAX})\n<b>/tipcurve</b> - Adjust the curve on the tip ({Configs.ClientConfig.TIP_MIN}-{Configs.ClientConfig.TIP_MAX})\n";

        private const ulong REPLAY_PLAYER_OFFSET = 1337UL;

        /// <summary>
        /// Const string, prefix of the name of the meshes created by the mod.
        /// </summary>
        private const string CURVED_STICK_MESH_NAME_PREFIX = "curvedStickMesh_";

        /// <summary>
        /// Const string, prefix of the name of the blade collider meshes baked by the mod (server-side).
        /// Only meshes with this prefix are ever destroyed by the mod.
        /// </summary>
        private const string CURVED_STICK_COLLIDER_MESH_NAME_PREFIX = "curvedStickColliderMesh_";

        /// <summary>
        /// Const string, prefix of the name of the skinned blade tape meshes created by the mod (client-side).
        /// Must not start with the prefix of the stick meshes, the tape would be mistaken for the stick.
        /// </summary>
        private const string CURVED_STICK_TAPE_MESH_NAME_PREFIX = "curvedStickTapeMesh_";

        /// <summary>
        /// Const string, tag used by the game for the blade colliders of a stick.
        /// </summary>
        private const string STICK_BLADE_TAG = "Stick Blade";

        /// <summary>
        /// Const string, name of the GameObject created by the mod to render the curved blade tape.
        /// </summary>
        private const string CURVED_TAPE_NAME = Constants.MOD_NAME + "_bladetape";

        /// <summary>
        /// Const string, name of the GameObject created by the mod to render the curved stick.
        /// </summary>
        private const string CURVED_STICK_NAME = Constants.MOD_NAME + "_stick";
        #endregion

        #region Fields/Properties
        /// <summary>
        /// Harmony, harmony instance to patch the Puck's code.
        /// </summary>
        private static readonly Harmony _harmony = new Harmony(Constants.MOD_NAME);

        /// <summary>
        /// Configs.ServerConfig, config set and sent by the server.
        /// </summary>
        private static Configs.ServerConfig ServerConfig { get; set; } = new Configs.ServerConfig();

        /// <summary>
        /// Configs.ServerConfig, config set by the client.
        /// </summary>
        private static Configs.ClientConfig ClientConfig { get; set; } = new Configs.ClientConfig();

        private static CurvedStickAsset _curvedStickAsset = null;

        /// <summary>
        /// ChatManager, cached instance of the ChatManager of the game.
        /// </summary>
        private static ChatManager _chatManager = null;

        /// <summary>
        /// HashSet of string, errors that were already logged by LogErrorOnce.
        /// </summary>
        private static readonly HashSet<string> _loggedErrors = new HashSet<string>();

        private static readonly LockDictionary<ulong, Configs.ClientConfig> _playersCurve = new LockDictionary<ulong, Configs.ClientConfig>();

        #region Client-Side
        private static DateTime _lastDateTimeAskStartupData = DateTime.MinValue;

        private static bool _hasRegisteredWithNamedMessageHandler = false;

        private static bool _serverHasResponded = false;

        /// <summary>
        /// Int, number of time client asked the server for startup data.
        /// </summary>
        private static int _askServerForStartupDataCount = 0;

        /// <summary>
        /// Dictionary of Mesh and Mesh, skinned copies made by the mod (value) of the blade tape meshes wound by the game (key).
        /// </summary>
        private static readonly Dictionary<Mesh, Mesh> _curvedTapeMeshes = new Dictionary<Mesh, Mesh>();

        /// <summary>
        /// List of GameObject, GameObjects added by the mod to the sticks to render the curved stick and the curved blade tape.
        /// Each one is the child of the renderer of the game that it replaces.
        /// </summary>
        private static readonly List<GameObject> _createdGameObjects = new List<GameObject>();

        /// <summary>
        /// Bool, true if the client asked to be warned because of versionning problems.
        /// </summary>
        private static bool _askForModOutOfDateWarning = false;

        /// <summary>
        /// Bool, true if the client needs to notify the user that the server is running an out of date version of the mod.
        /// </summary>
        private static bool _addServerModVersionOutOfDateMessage = false;
        #endregion

        #region Server-Side
        private static bool _updateAllSticksForReplay = false;
        private static readonly LockList<ulong> _sticksToUpdate = new LockList<ulong>();

        private static int _frameCounter = 0;

        /// <summary>
        /// LockDictionary of ulong and DateTime, last time a mod out of date message was sent to a client (ulong clientId).
        /// </summary>
        private static readonly LockDictionary<ulong, DateTime> _sentOutOfDateMessage = new LockDictionary<ulong, DateTime>();
        #endregion
        #endregion

        /// <summary>
        /// Class that patches the Update event from PhysicsManager.
        /// </summary>
        [HarmonyPatch(typeof(PhysicsManager), "Update")]
        public class PhysicsManager_Update_Patch {
            [HarmonyPrefix]
            public static bool Prefix() {
                if (!ServerFunc.IsDedicatedServer())
                    return true;

                try {
                    if (_updateAllSticksForReplay) {
                        _updateAllSticksForReplay = false;

                        foreach (Player player in PlayerRegistry.GetReplayPlayers().ToList()) {
                            Configs.ClientConfig playerCurve;
                            PlayerHandedness handedness;
                            try {
                                playerCurve = _playersCurve[player.OwnerClientId - REPLAY_PLAYER_OFFSET];
                                Player realPlayer = PlayerRegistry.GetPlayerByClientId(player.OwnerClientId - REPLAY_PLAYER_OFFSET);
                                if (!realPlayer)
                                    continue;

                                handedness = realPlayer.Handedness;
                            }
                            catch (KeyNotFoundException) {
                                continue;
                            }
                            catch (NullReferenceException) {
                                continue;
                            }

                            SetCurvedStick(player, playerCurve, handedness);
                        }

                        NetworkCommunication.SendDataToAll(nameof(SetCurvedStick) + "ALLREPLAY", "1", Constants.FROM_SERVER_TO_CLIENT, ServerConfig);
                    }
                    else {
                        if (++_frameCounter % 20 == 0) { // Check and send sticks update every x frames.
                            _frameCounter = 0;
                            List<ulong> sticksToUpdate = new List<ulong>(_sticksToUpdate);
                            _sticksToUpdate.Clear();

                            StringBuilder dataToSend = new StringBuilder();
                            foreach (ulong clientId in sticksToUpdate) {
                                Player player = PlayerRegistry.GetPlayerByClientId(clientId);
                                if (player == null || !player)
                                    continue;

                                Configs.ClientConfig playerCurve;
                                try {
                                    playerCurve = _playersCurve[clientId];
                                }
                                catch (KeyNotFoundException) {
                                    continue;
                                }

                                SetCurvedStick(player, playerCurve);
                                dataToSend.Append($"{clientId};{FormatCurveStickForCommunication(playerCurve)}!");
                            }

                            string dataToSendStr = dataToSend.ToString();
                            if (!string.IsNullOrEmpty(dataToSendStr))
                                NetworkCommunication.SendDataToAll(nameof(SetCurvedStick) + "ALL", dataToSendStr.Substring(0, dataToSendStr.Length - 1), Constants.FROM_SERVER_TO_CLIENT, ServerConfig);
                        }
                    }
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(PhysicsManager_Update_Patch)} Prefix().\n{ex}");
                }

                return true;
            }
        }

        /// <summary>
        /// Class that patches the Server_SpawnStick event from Player.
        /// </summary>
        [HarmonyPatch(typeof(Player), nameof(Player.Server_SpawnStick))]
        public static class Player_Server_SpawnStick_Patch {
            [HarmonyPostfix]
            public static void Postfix(Player __instance, Vector3 position, Quaternion rotation, PlayerRole role) {
                if (!ServerFunc.IsDedicatedServer())
                    return;

                try {
                    new Timer(UpdateStickTimerCallback, __instance.OwnerClientId, 150, Timeout.Infinite);
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(Player_Server_SpawnStick_Patch)} Postfix().\n{ex}");
                }
            }
        }

        /// <summary>
        /// Class that patches the Update event from PhysicsManager.
        /// </summary>
        [HarmonyPatch(typeof(PhysicsManager), "Update")]
        public class PhysicsManager_Update_ClientPatch { // TODO : Check for better function for this.
            [HarmonyPostfix]
            public static void Postfix() {
                // If this is the server, do not use the patch.
                if (ServerFunc.IsDedicatedServer() || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsConnectedClient)
                    return;

                try {
                    if (!_hasRegisteredWithNamedMessageHandler || !_serverHasResponded) {
                        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(Constants.FROM_SERVER_TO_CLIENT, ReceiveData);
                        _hasRegisteredWithNamedMessageHandler = true;

                        DateTime now = DateTime.UtcNow;
                        if (_lastDateTimeAskStartupData + TimeSpan.FromSeconds(5) < now && _askServerForStartupDataCount++ < 12) {
                            _lastDateTimeAskStartupData = now;
                            NetworkCommunication.SendData(ASK_SERVER_FOR_DATA, "1", NetworkManager.ServerClientId, Constants.FROM_CLIENT_TO_SERVER, ClientConfig);
                            SendNewCurvedStickValues();
                        }
                    }
                    else if (_askForModOutOfDateWarning) {
                        _askForModOutOfDateWarning = false;
                        NetworkCommunication.SendData(Constants.MOD_NAME + "_modoutofdate", "1", NetworkManager.ServerClientId, Constants.FROM_CLIENT_TO_SERVER, ClientConfig);
                    }
                    else if (_addServerModVersionOutOfDateMessage) {
                        _addServerModVersionOutOfDateMessage = false;
                        AddClientChatMessage($"Server's {Constants.WORKSHOP_MOD_NAME} mod is out of date. Some functionalities might not work properly.");
                    }
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(PhysicsManager_Update_ClientPatch)} Postfix().\n{ex}");
                }
            }
        }

        /// <summary>
        /// Class that patches the Client_SendChatMessage event from ChatManager.
        /// </summary>
        [HarmonyPatch(typeof(ChatManager), "Client_SendChatMessage")]
        public class ChatManager_Client_SendChatMessage_Patch {
            [HarmonyPrefix]
            public static bool Prefix(string content, bool isQuickChat, bool isTeamChat) {
                try {
                    // If this is the server, do not use the patch.
                    if (ServerFunc.IsDedicatedServer())
                        return true;

                    if (content.StartsWith(@"/")) {
                        content = content.ToLowerInvariant();

                        bool changeCurve = false;
                        if (content.StartsWith(@"/curve") || content.StartsWith(@"/resetcurve")) {
                            if (content.StartsWith(@"/resetcurve"))
                                content += "0 0 0 0";

                            content = content.Replace("/resetcurve", "").Replace(@"/curve", "").Trim();

                            if (string.IsNullOrEmpty(content)) {
                                AddClientChatMessage($"The curve is {FormatCurveStickForCommunication(ClientConfig).Replace(';', ' ')}");
                                return false;
                            }
                            else {
                                string[] splittedMessageCurve = content.Split(' ');
                                for (int i = 0; i < splittedMessageCurve.Length; i++) {
                                    if (int.TryParse(splittedMessageCurve[i], out int curveValue)) {
                                        switch (i) {
                                            case 0:
                                                if (curveValue > Configs.ClientConfig.HEEL_MAX)
                                                    curveValue = Configs.ClientConfig.HEEL_MAX;
                                                else if (curveValue < Configs.ClientConfig.HEEL_MIN)
                                                    curveValue = Configs.ClientConfig.HEEL_MIN;

                                                ClientConfig.HeelCurve = curveValue;
                                                break;

                                            case 1:
                                                if (curveValue > Configs.ClientConfig.MIDDLE_MAX)
                                                    curveValue = Configs.ClientConfig.MIDDLE_MAX;
                                                else if (curveValue < Configs.ClientConfig.MIDDLE_MIN)
                                                    curveValue = Configs.ClientConfig.MIDDLE_MIN;

                                                ClientConfig.MiddleCurve = curveValue;
                                                break;

                                            case 2:
                                                if (curveValue > Configs.ClientConfig.TOE_MAX)
                                                    curveValue = Configs.ClientConfig.TOE_MAX;
                                                else if (curveValue < Configs.ClientConfig.TOE_MIN)
                                                    curveValue = Configs.ClientConfig.TOE_MIN;

                                                ClientConfig.ToeCurve = curveValue;
                                                break;

                                            case 3:
                                                if (curveValue > Configs.ClientConfig.TIP_MAX)
                                                    curveValue = Configs.ClientConfig.TIP_MAX;
                                                else if (curveValue < Configs.ClientConfig.TIP_MIN)
                                                    curveValue = Configs.ClientConfig.TIP_MIN;

                                                ClientConfig.TipCurve = curveValue;
                                                break;
                                        }

                                        changeCurve = true;
                                    }
                                }
                            }
                        }
                        else if (content.StartsWith(@"/heelcurve")) {
                            content = content.Replace(@"/heelcurve", "").Trim();

                            if (string.IsNullOrEmpty(content)) {
                                AddClientChatMessage($"The heel curve is {ClientConfig.HeelCurve}");
                                return false;
                            }
                            else {
                                if (int.TryParse(content, out int heelCurveValue)) {
                                    if (heelCurveValue > Configs.ClientConfig.HEEL_MAX)
                                        heelCurveValue = Configs.ClientConfig.HEEL_MAX;
                                    else if (heelCurveValue < Configs.ClientConfig.HEEL_MIN)
                                        heelCurveValue = Configs.ClientConfig.HEEL_MIN;

                                    ClientConfig.HeelCurve = heelCurveValue;
                                    changeCurve = true;
                                }
                            }
                        }
                        else if (content.StartsWith(@"/middlecurve")) {
                            content = content.Replace(@"/middlecurve", "").Trim();

                            if (string.IsNullOrEmpty(content)) {
                                AddClientChatMessage($"The middle curve is {ClientConfig.MiddleCurve}");
                                return false;
                            }
                            else {
                                if (int.TryParse(content, out int middleCurveValue)) {
                                    if (middleCurveValue > Configs.ClientConfig.MIDDLE_MAX)
                                        middleCurveValue = Configs.ClientConfig.MIDDLE_MAX;
                                    else if (middleCurveValue < Configs.ClientConfig.MIDDLE_MIN)
                                        middleCurveValue = Configs.ClientConfig.MIDDLE_MIN;

                                    ClientConfig.MiddleCurve = middleCurveValue;
                                    changeCurve = true;
                                }
                            }
                        }
                        else if (content.StartsWith(@"/toecurve")) {
                            content = content.Replace(@"/toecurve", "").Trim();

                            if (string.IsNullOrEmpty(content)) {
                                AddClientChatMessage($"The toe curve is {ClientConfig.ToeCurve}");
                                return false;
                            }
                            else {
                                if (int.TryParse(content, out int toeCurveValue)) {
                                    if (toeCurveValue > Configs.ClientConfig.TOE_MAX)
                                        toeCurveValue = Configs.ClientConfig.TOE_MAX;
                                    else if (toeCurveValue < Configs.ClientConfig.TOE_MIN)
                                        toeCurveValue = Configs.ClientConfig.TOE_MIN;

                                    ClientConfig.ToeCurve = toeCurveValue;
                                    changeCurve = true;
                                }
                            }
                        }
                        else if (content.StartsWith(@"/tipcurve")) {
                            content = content.Replace(@"/tipcurve", "").Trim();

                            if (string.IsNullOrEmpty(content)) {
                                AddClientChatMessage($"The tip curve is {ClientConfig.TipCurve}");
                                return false;
                            }
                            else {
                                if (int.TryParse(content, out int tipCurveValue)) {
                                    if (tipCurveValue > Configs.ClientConfig.TIP_MAX)
                                        tipCurveValue = Configs.ClientConfig.TIP_MAX;
                                    else if (tipCurveValue < Configs.ClientConfig.TIP_MIN)
                                        tipCurveValue = Configs.ClientConfig.TIP_MIN;

                                    ClientConfig.TipCurve = tipCurveValue;
                                    changeCurve = true;
                                }
                            }
                        }
                        else if (content.StartsWith(@"/curvehelp")) {
                            AddClientChatMessage(HELP_MESSAGE);
                            return false;
                        }

                        if (changeCurve) {
                            SendNewCurvedStickValues();
                            return false;
                        }
                    }
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(ChatManager_Client_SendChatMessage_Patch)} Prefix().\n{ex}");
                }

                return true;
            }

            [HarmonyPostfix]
            public static void Postfix(string content, bool isQuickChat, bool isTeamChat) {
                try {
                    // If this is the server, do not use the patch.
                    if (ServerFunc.IsDedicatedServer())
                        return;

                    if (content.StartsWith(@"/")) {
                        content = content.ToLowerInvariant();

                        if (content == @"/help")
                            AddClientChatMessage(HELP_MESSAGE);
                    }
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(ChatManager_Client_SendChatMessage_Patch)} Postfix().\n{ex}");
                }
            }
        }

        /// <summary>
        /// Class that patches the Server_SetGameState event from GameManager.
        /// </summary>
        [HarmonyPatch(typeof(GameManager), nameof(GameManager.Server_SetGameState))]
        public class GameManager_Server_SetGameState_Patch {
            [HarmonyPostfix]
            public static void Postfix(GamePhase? phase, int? tick, int? period, int? blueScore, int? redScore, bool? isOvertime) {
                try {
                    // If this is not the server, do not use the patch.
                    if (!ServerFunc.IsDedicatedServer())
                        return;

                    if (phase != GamePhase.PreGame)
                        return;

                    _sentOutOfDateMessage.Clear();
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(GameManager_Server_SetGameState_Patch)} Postfix().\n{ex}");
                }
            }
        }

        /// <summary>
        /// Class that patches the SetSkinID event from StickMesh.
        /// Used to give the material set by the game to the curved stick of the mod.
        /// </summary>
        [HarmonyPatch(typeof(StickMesh), nameof(StickMesh.SetSkinID))]
        public class StickMesh_SetSkinID_Patch {
            [HarmonyPostfix]
            public static void Postfix(StickMesh __instance) {
                // If this is the server, do not use the patch.
                if (ServerFunc.IsDedicatedServer())
                    return;

                try {
                    GameObject stickGameObject = GetStickGameObject(__instance.gameObject);
                    if (!stickGameObject)
                        return;

                    // Nothing to do if the stick has not been curved by the mod yet.
                    SkinnedMeshRenderer curvedStickRenderer = GetCurvedStickRenderer(stickGameObject);
                    MeshRenderer stickMeshRenderer = stickGameObject.GetComponent<MeshRenderer>();
                    if (curvedStickRenderer && stickMeshRenderer)
                        curvedStickRenderer.sharedMaterials = stickMeshRenderer.sharedMaterials;
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(StickMesh_SetSkinID_Patch)} Postfix().\n{ex}");
                }
            }
        }

        /// <summary>
        /// Class that patches the SetBladeTapeID event from StickMesh.
        /// Used to give the tape just wound by the game to the curved blade tape of the mod.
        /// </summary>
        [HarmonyPatch(typeof(StickMesh), nameof(StickMesh.SetBladeTapeID))]
        public class StickMesh_SetBladeTapeID_Patch {
            [HarmonyPostfix]
            public static void Postfix(StickMesh __instance) {
                // If this is the server, do not use the patch.
                if (ServerFunc.IsDedicatedServer())
                    return;

                try {
                    // Nothing to do if the stick has not been curved by the mod yet.
                    MeshFilter tapeMeshFilter = GetBladeTapeMeshFilter(__instance.gameObject);
                    if (!tapeMeshFilter || !tapeMeshFilter.transform.Find(CURVED_TAPE_NAME))
                        return;

                    GameObject stickGameObject = GetStickGameObject(__instance.gameObject);
                    if (!stickGameObject)
                        return;

                    SetCurvedTapeClient(tapeMeshFilter, GetCurvedStickRenderer(stickGameObject));
                }
                catch (Exception ex) {
                    Logging.LogError($"Error in {nameof(StickMesh_SetBladeTapeID_Patch)} Postfix().\n{ex}");
                }
            }
        }

        /// <summary>
        /// Method called when the game state has changed.
        /// Used on the server-side to update the sticks of the replay players when a replay starts.
        /// </summary>
        /// <param name="message">GameStateChanged, content of the event.</param>
        public static void Event_OnGameStateChanged(GameStateChanged message) {
            if (!ServerFunc.IsDedicatedServer())
                return;

            try {
                GameState oldGameState = message.OldGameState;
                GameState newGameState = message.NewGameState;

                if (oldGameState.Phase == newGameState.Phase)
                    return;

                if (newGameState.Phase != GamePhase.Replay)
                    return;

                _ = Resources.UnloadUnusedAssets();
                new Timer(UpdateAllSticksForReplayTimerCallback, null, 500, Timeout.Infinite);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_OnGameStateChanged)}.\n{ex}");
            }
        }

        /// <summary>
        /// Method called when a client has connected (joined a server) on the server-side.
        /// Used to set server-sided stuff after the game has loaded.
        /// </summary>
        /// <param name="message">ClientConnectedToServer, content of the event.</param>
        public static void Event_OnClientConnectedToServer(ClientConnectedToServer message) {
            if (!ServerFunc.IsDedicatedServer())
                return;

            try {
                if (NetworkManager.Singleton != null && !_hasRegisteredWithNamedMessageHandler) {
                    Logging.Log($"RegisterNamedMessageHandler {Constants.FROM_CLIENT_TO_SERVER}.", ServerConfig);
                    NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(Constants.FROM_CLIENT_TO_SERVER, ReceiveData);
                    _hasRegisteredWithNamedMessageHandler = true;
                }
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_OnClientConnectedToServer)}.\n{ex}");
            }
        }

        /// <summary>
        /// Method called when a client has disconnected (left a server) on the server-side.
        /// Used to remove the data kept for that client.
        /// </summary>
        /// <param name="message">ClientDisconnectedFromServer, content of the event.</param>
        public static void Event_OnClientDisconnectedFromServer(ClientDisconnectedFromServer message) {
            if (!ServerFunc.IsDedicatedServer())
                return;

            try {
                ulong clientId = message.ClientId;

                _sentOutOfDateMessage.Remove(clientId);
                _playersCurve.Remove(clientId);
                _sticksToUpdate.Remove(clientId);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_OnClientDisconnectedFromServer)}.\n{ex}");
            }
        }

        /// <summary>
        /// Method that manages received data from client-server communications.
        /// </summary>
        /// <param name="clientId">Ulong, Id of the client that sent the data. (0 if the server sent the data)</param>
        /// <param name="reader">FastBufferReader, stream containing the received data.</param>
        public static void ReceiveData(ulong clientId, FastBufferReader reader) {
            try {
                string dataName, dataStr;
                if (clientId == NetworkManager.ServerClientId) // If client Id is 0, we received data from the server, so we are client-sided.
                    (dataName, dataStr) = NetworkCommunication.GetData(clientId, reader, ClientConfig);
                else
                    (dataName, dataStr) = NetworkCommunication.GetData(clientId, reader, ServerConfig);

                switch (dataName) {
                    case Constants.MOD_NAME + "_" + nameof(MOD_VERSION): // CLIENT-SIDE : Mod version check, warn if client and server versions are not the same.
                        _serverHasResponded = true;
                        if (MOD_VERSION == dataStr)
                            break;
                        else if (OLD_MOD_VERSIONS.Contains(dataStr)) {
                            _addServerModVersionOutOfDateMessage = true;
                            break;
                        }

                        _askForModOutOfDateWarning = true;
                        break;

                    case nameof(SetCurvedStick):
                        SetCurvedStickClientReceiveData(dataStr);
                        break;

                    case nameof(SetCurvedStick) + "ALL":
                        foreach (string playerCurvedStickDataStr in dataStr.Split('!'))
                            SetCurvedStickClientReceiveData(playerCurvedStickDataStr);
                        break;

                    case nameof(SetCurvedStick) + "ALLREPLAY":
                        if (dataStr != "1")
                            return;

                        foreach (Player _player in PlayerRegistry.GetReplayPlayers().ToList()) {
                            Player realPlayer = PlayerRegistry.GetPlayerByClientId(_player.OwnerClientId - REPLAY_PLAYER_OFFSET);
                            if (!realPlayer)
                                continue;

                            if (realPlayer.IsLocalPlayer)
                                SetCurvedStick(_player, ClientConfig, realPlayer.Handedness);
                            else if (_playersCurve.TryGetValue(_player.OwnerClientId - REPLAY_PLAYER_OFFSET, out Configs.ClientConfig replayPlayerCurve))
                                SetCurvedStick(_player, replayPlayerCurve, realPlayer.Handedness);
                        }
                        break;

                    case Constants.MOD_NAME + "_modoutofdate": // SERVER-SIDE : Warn the client that the mod is out of date.
                        if (dataStr != "1")
                            break;

                        //NetworkManager.Singleton.DisconnectClient(clientId,
                        //$"Mod is out of date. Please unsubscribe from {Constants.WORKSHOP_MOD_NAME} in the workshop and restart your game to update.");

                        if (!_sentOutOfDateMessage.TryGetValue(clientId, out DateTime lastCheckTime)) {
                            lastCheckTime = DateTime.MinValue;
                            _sentOutOfDateMessage.Add(clientId, lastCheckTime);
                        }

                        DateTime utcNow = DateTime.UtcNow;
                        if (lastCheckTime + TimeSpan.FromSeconds(900) < utcNow) {
                            Player outOfDatePlayer = PlayerRegistry.GetPlayerByClientId(clientId);
                            if (!outOfDatePlayer || string.IsNullOrEmpty(outOfDatePlayer.Username))
                                break;

                            ChatManager chatManager = GetChatManager();
                            if (!chatManager)
                                break;

                            Logging.Log($"Warning client {clientId} mod out of date.", ServerConfig);
                            chatManager.Server_BroadcastChatMessage($"{outOfDatePlayer.Username} : {Constants.WORKSHOP_MOD_NAME} Mod is out of date. Please unsubscribe from {Constants.WORKSHOP_MOD_NAME} in the workshop and restart your game to update.");
                            _sentOutOfDateMessage[clientId] = utcNow;
                        }
                        break;

                    case ASK_SERVER_FOR_DATA: // SERVER-SIDE : Send the necessary data to client.
                        if (dataStr != "1")
                            break;

                        NetworkCommunication.SendData(Constants.MOD_NAME + "_" + nameof(MOD_VERSION), MOD_VERSION, clientId, Constants.FROM_SERVER_TO_CLIENT, ServerConfig);
                        StringBuilder dataToSend = new StringBuilder();
                        Dictionary<ulong, Configs.ClientConfig> playersCurve = new Dictionary<ulong, Configs.ClientConfig>(_playersCurve);
                        foreach (KeyValuePair<ulong, Configs.ClientConfig> curve in playersCurve)
                            dataToSend.Append($"{curve.Key};{FormatCurveStickForCommunication(curve.Value)}!");

                        string dataToSendStr = dataToSend.ToString();
                        if (!string.IsNullOrEmpty(dataToSendStr))
                            NetworkCommunication.SendData(nameof(SetCurvedStick) + "ALL", dataToSendStr.Substring(0, dataToSendStr.Length - 1), clientId, Constants.FROM_SERVER_TO_CLIENT, ServerConfig);
                        break;

                    case Constants.NEW_CURVED_STICK_VALUES: // SERVER-SIDE : Receive new stick values and asks everyone to update it.
                        string[] splittedDataStrNewCurveStickValues = dataStr.Split(';');
                        if (!_playersCurve.TryGetValue(clientId, out Configs.ClientConfig curveNewCurveStickValues)) {
                            curveNewCurveStickValues = new Configs.ClientConfig();
                            _playersCurve.Add(clientId, curveNewCurveStickValues);
                        }

                        curveNewCurveStickValues.HeelCurve = int.Parse(splittedDataStrNewCurveStickValues[0]);
                        curveNewCurveStickValues.MiddleCurve = int.Parse(splittedDataStrNewCurveStickValues[1]);
                        curveNewCurveStickValues.ToeCurve = int.Parse(splittedDataStrNewCurveStickValues[2]);
                        curveNewCurveStickValues.TipCurve = int.Parse(splittedDataStrNewCurveStickValues[3]);

                        curveNewCurveStickValues.CheckCurveValues();

                        _sticksToUpdate.Add(clientId);
                        break;
                }
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(ReceiveData)}.\n{ex}");
            }
        }

        private static void SetCurvedStickClientReceiveData(string dataStr) {
            try {
                string[] splittedDataStrSetCurvedStick = dataStr.Split(';');
                ulong clientId = ulong.Parse(splittedDataStrSetCurvedStick[0]);
                if (!_playersCurve.TryGetValue(clientId, out Configs.ClientConfig curveSetCurvedStick)) {
                    curveSetCurvedStick = new Configs.ClientConfig();
                    _playersCurve.Add(clientId, curveSetCurvedStick);
                }

                curveSetCurvedStick.HeelCurve = int.Parse(splittedDataStrSetCurvedStick[1]);
                curveSetCurvedStick.MiddleCurve = int.Parse(splittedDataStrSetCurvedStick[2]);
                curveSetCurvedStick.ToeCurve = int.Parse(splittedDataStrSetCurvedStick[3]);
                curveSetCurvedStick.TipCurve = int.Parse(splittedDataStrSetCurvedStick[4]);

                Player player = PlayerRegistry.GetPlayerByClientId(clientId);
                if (player == null || !player)
                    return;

                SetCurvedStick(player, curveSetCurvedStick);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(SetCurvedStickClientReceiveData)}.\n{ex}");
            }
        }

        private static void UpdateStickTimerCallback(object stateInfo) {
            try {
                _sticksToUpdate.Add((ulong)stateInfo);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(UpdateStickTimerCallback)}.\n{ex}");
            }
        }

        private static void UpdateAllSticksForReplayTimerCallback(object stateInfo) {
            try {
                _updateAllSticksForReplay = true;
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(UpdateAllSticksForReplayTimerCallback)}.\n{ex}");
            }
        }

        private static void SetCurvedStick(Player player, Configs.ClientConfig curve) {
            if (!player || player.Role != PlayerRole.Attacker)
                return;

            SetCurvedStick(player, curve, player.Handedness);
        }

        private static void SetCurvedStick(Player player, Configs.ClientConfig curve, PlayerHandedness handedness) {
            try {
                if (!player || player.Role != PlayerRole.Attacker)
                    return;

                if (_curvedStickAsset == null) {
                    _curvedStickAsset = new GameObject(Constants.MOD_NAME + "CurvedStickAsset").AddComponent<CurvedStickAsset>();
                    _curvedStickAsset.LoadAssets();
                }

                if (_curvedStickAsset.Meshes.Count == 0 || _curvedStickAsset.Errors.Count != 0) {
                    if (_curvedStickAsset.Meshes.Count == 0)
                        Logging.LogError("No mesh found in the assets.");
                    foreach (string error in _curvedStickAsset.Errors)
                        Logging.LogError(error);

                    return;
                }

                // Find parent stickMesh object.
                GameObject stickMesh = GetStickMeshGameObject(player);
                if (!stickMesh)
                    return;

                string handednessStr;
                if (handedness == PlayerHandedness.Right)
                    handednessStr = CurvedStickAsset.RIGHT;
                else
                    handednessStr = CurvedStickAsset.LEFT;

                if (!ServerFunc.IsDedicatedServer()) {
                    SkinnedMeshRenderer prefabSkinnedMeshRendererStick = _curvedStickAsset.Meshes[CurvedStickAsset.STICK].transform.GetComponentInChildren<SkinnedMeshRenderer>();
                    SetCurvedStickMagicClient(stickMesh, prefabSkinnedMeshRendererStick, curve, handednessStr);
                }
                else {
                    Transform curvedBladeTransform = _curvedStickAsset.Meshes[CurvedStickAsset.BLADE].transform;
                    SkinnedMeshRenderer prefabSkinnedMeshRendererBlade = curvedBladeTransform.GetComponentInChildren<SkinnedMeshRenderer>();

                    // Set blade colliders for puck and stick.
                    List<GameObject> bladeGameObjects = GetBladeColliderGameObjects(stickMesh);
                    if (bladeGameObjects.Count == 0) {
                        LogErrorOnce("No blade collider found in the stick, the curve can't be applied to the collisions.");
                        return;
                    }

                    foreach (GameObject bladeGameObject in bladeGameObjects) {
                        SetCurvedStickMagicServer(bladeGameObject, prefabSkinnedMeshRendererBlade, curve, handednessStr);
                        ChangeLayerOfAllChild(bladeGameObject.transform, bladeGameObject.layer);
                    }
                }
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(SetCurvedStick)}.\n{ex}");
            }
        }

        #region Stick hierarchy
        /// <summary>
        /// Function that finds the stick mesh GameObject (parent of the meshes and colliders) of the stick of a player.
        /// </summary>
        /// <param name="player">Player, player to find the stick mesh for.</param>
        /// <returns>GameObject, stick mesh GameObject or null if the player has no stick.</returns>
        private static GameObject GetStickMeshGameObject(Player player) {
            Transform stickMeshTransform = FindChildByPath(player.gameObject.transform, "Stick (Attacker)(Clone)", "Rotation Container", "Stick Mesh (Attacker)");
            if (stickMeshTransform)
                return stickMeshTransform.gameObject;

            // Fallback on the references kept by the game if the objects are not named as expected.
            // Never on a goalie stick: the curve is made for the attacker blade, and its colliders must stay as they are.
            if (player.Stick && player.Stick.StickMesh && !IsGoalieStick(player, player.Stick))
                return player.Stick.StickMesh.gameObject;

            return null;
        }

        /// <summary>
        /// Function that tells if a stick was spawned from the goalie stick prefab of the game.
        /// </summary>
        /// <param name="player">Player, owner of the stick.</param>
        /// <param name="stick">Stick, stick to check.</param>
        /// <returns>Bool, true if the stick is a goalie stick, or if that can't be told.</returns>
        private static bool IsGoalieStick(Player player, Stick stick) {
            try {
                Stick goaliePrefab = GetPrivateField<Stick>(typeof(Player), player, "stickGoaliePrefab");
                if (goaliePrefab)
                    return stick.gameObject.name.StartsWith(goaliePrefab.gameObject.name);
            }
            catch (Exception ex) {
                LogErrorOnce($"Can't read {nameof(Player)}.stickGoaliePrefab.\n{ex}");
            }

            // Prefab not found : only trust a stick named as an attacker one.
            return !stick.gameObject.name.Contains("Attacker");
        }

        /// <summary>
        /// Function that finds the GameObject containing the renderer of the stick. (client-side)
        /// </summary>
        /// <param name="stickMesh">GameObject, stick mesh GameObject of the stick.</param>
        /// <returns>GameObject, GameObject containing the renderer of the stick or null if not found.</returns>
        private static GameObject GetStickGameObject(GameObject stickMesh) {
            Transform stickTransform = FindChildByPath(stickMesh.transform, "stick_attacker", "Stick (Attacker)");
            if (stickTransform)
                return stickTransform.gameObject;

            // Fallback on the reference kept by the game if the objects are not named as expected.
            MeshRenderer stickMeshRenderer = GetStickMeshField<MeshRenderer>(stickMesh, "stickMeshRenderer");
            if (stickMeshRenderer)
                return stickMeshRenderer.gameObject;

            return null;
        }

        /// <summary>
        /// Function that finds the renderer of the curved stick added by the mod to a stick. (client-side)
        /// </summary>
        /// <param name="stickGameObject">GameObject, GameObject containing the renderer of the stick of the game.</param>
        /// <returns>SkinnedMeshRenderer, renderer of the curved stick or null if the stick has not been curved by the mod yet.</returns>
        private static SkinnedMeshRenderer GetCurvedStickRenderer(GameObject stickGameObject) {
            Transform curvedStickTransform = stickGameObject.transform.Find(CURVED_STICK_NAME);
            return curvedStickTransform ? curvedStickTransform.GetComponent<SkinnedMeshRenderer>() : null;
        }

        /// <summary>
        /// Function that finds the MeshFilter of the blade tape of the stick. (client-side)
        /// </summary>
        /// <param name="stickMesh">GameObject, stick mesh GameObject of the stick.</param>
        /// <returns>MeshFilter, MeshFilter of the blade tape or null if not found.</returns>
        private static MeshFilter GetBladeTapeMeshFilter(GameObject stickMesh) {
            Transform bladeTapeTransform = FindChildByPath(stickMesh.transform, "stick_attacker", "Blade Tape (Attacker)");
            if (bladeTapeTransform) {
                MeshFilter bladeTapeMeshFilter = bladeTapeTransform.GetComponent<MeshFilter>();
                if (bladeTapeMeshFilter)
                    return bladeTapeMeshFilter;
            }

            // Fallback on the reference kept by the game if the objects are not named as expected.
            StickMesh stickMeshComponent = GetStickMeshComponent(stickMesh);
            if (stickMeshComponent && stickMeshComponent.BladeTapeRenderer)
                return stickMeshComponent.BladeTapeRenderer.GetComponent<MeshFilter>();

            return null;
        }

        /// <summary>
        /// Function that finds the GameObjects containing the colliders of the blade of the stick. (server-side)
        /// </summary>
        /// <param name="stickMesh">GameObject, stick mesh GameObject of the stick.</param>
        /// <returns>List of GameObject, GameObjects containing the blade colliders.</returns>
        private static List<GameObject> GetBladeColliderGameObjects(GameObject stickMesh) {
            List<GameObject> bladeGameObjects = new List<GameObject>();

            foreach (string collidersName in new string[] { "Puck Colliders", "Stick Colliders" }) {
                Transform bladeTransform = FindChildByPath(stickMesh.transform, collidersName, "Blade");
                if (bladeTransform && bladeTransform.GetComponent<MeshCollider>())
                    bladeGameObjects.Add(bladeTransform.gameObject);
            }

            if (bladeGameObjects.Count != 0)
                return bladeGameObjects;

            // Fallback on the reference kept by the game and on the blade tag if the objects are not named as expected.
            StickMesh stickMeshComponent = GetStickMeshComponent(stickMesh);
            if (stickMeshComponent && stickMeshComponent.BladeCollider is MeshCollider)
                bladeGameObjects.Add(stickMeshComponent.BladeCollider.gameObject);

            foreach (MeshCollider meshCollider in stickMesh.GetComponentsInChildren<MeshCollider>(true)) {
                try {
                    if (meshCollider.CompareTag(STICK_BLADE_TAG) && !bladeGameObjects.Contains(meshCollider.gameObject))
                        bladeGameObjects.Add(meshCollider.gameObject);
                }
                catch (UnityException) { } // Tag not defined in the game.
            }

            return bladeGameObjects;
        }

        /// <summary>
        /// Function that finds the StickMesh component linked to a stick mesh GameObject.
        /// </summary>
        /// <param name="stickMesh">GameObject, stick mesh GameObject of the stick.</param>
        /// <returns>StickMesh, StickMesh component or null if not found.</returns>
        private static StickMesh GetStickMeshComponent(GameObject stickMesh) {
            StickMesh stickMeshComponent = stickMesh.GetComponent<StickMesh>();
            if (!stickMeshComponent)
                stickMeshComponent = stickMesh.GetComponentInParent<StickMesh>();
            if (!stickMeshComponent)
                stickMeshComponent = stickMesh.GetComponentInChildren<StickMesh>(true);

            return stickMeshComponent;
        }

        /// <summary>
        /// Function that reads a private reference of the StickMesh component linked to a stick mesh GameObject.
        /// </summary>
        /// <typeparam name="T">Type of the reference.</typeparam>
        /// <param name="stickMesh">GameObject, stick mesh GameObject of the stick.</param>
        /// <param name="fieldName">String, name of the private field of StickMesh.</param>
        /// <returns>T, value of the field or null if not found.</returns>
        private static T GetStickMeshField<T>(GameObject stickMesh, string fieldName) where T : UnityEngine.Object {
            try {
                StickMesh stickMeshComponent = GetStickMeshComponent(stickMesh);
                if (!stickMeshComponent)
                    return null;

                return GetPrivateField<T>(typeof(StickMesh), stickMeshComponent, fieldName);
            }
            catch (Exception ex) {
                LogErrorOnce($"Can't read {nameof(StickMesh)}.{fieldName}.\n{ex}");
            }

            return null;
        }

        /// <summary>
        /// Function that finds a child of a transform by following a path of names.
        /// </summary>
        /// <param name="root">Transform, transform where to start the search.</param>
        /// <param name="names">Array of string, names of the children to follow.</param>
        /// <returns>Transform, child found or null if one of the names was not found.</returns>
        private static Transform FindChildByPath(Transform root, params string[] names) {
            Transform current = root;
            foreach (string name in names) {
                if (!current)
                    return null;

                current = current.Find(name);
            }

            return current;
        }

        /// <summary>
        /// Method that logs an error only the first time it happens, to not flood the logs with an error that happens for every stick.
        /// </summary>
        /// <param name="msg">String, message to log.</param>
        private static void LogErrorOnce(string msg) {
            lock (_loggedErrors) {
                if (!_loggedErrors.Add(msg))
                    return;
            }

            Logging.LogError(msg);
        }
        #endregion

        /// <summary>
        /// Method that keeps track of a GameObject added by the mod to a stick, to remove it when the mod is disabled.
        /// </summary>
        /// <param name="gameObject">GameObject, GameObject added by the mod.</param>
        private static void AddCreatedGameObject(GameObject gameObject) {
            _createdGameObjects.RemoveAll(x => !x);
            _createdGameObjects.Add(gameObject);
        }

        /// <summary>
        /// Method that removes the curved sticks and curved blade tapes added by the mod, and shows the ones of the game again.
        /// </summary>
        private static void RemoveCreatedGameObjects() {
            foreach (GameObject createdGameObject in _createdGameObjects) {
                if (!createdGameObject)
                    continue;

                if (createdGameObject.transform.parent) {
                    MeshRenderer originalMeshRenderer = createdGameObject.transform.parent.GetComponent<MeshRenderer>();
                    if (originalMeshRenderer)
                        originalMeshRenderer.forceRenderingOff = false;
                }

                UnityEngine.Object.Destroy(createdGameObject);
            }

            _createdGameObjects.Clear();
        }

        private static void ChangeLayerOfAllChild(Transform transform, int layer) {
            try {
                for (int i = 0; i < transform.childCount; i++)
                    ChangeLayerOfAllChild(transform.GetChild(i), layer);

                transform.gameObject.layer = layer;
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(ChangeLayerOfAllChild)}.\n{ex}");
            }
        }

        private static void SetCurvedStickMagicClient(GameObject stickMesh, SkinnedMeshRenderer prefabSkinnedMeshRenderer, Configs.ClientConfig curve,
            string handedness) {
            try {
                GameObject stickGameObject = GetStickGameObject(stickMesh);
                if (!stickGameObject) {
                    LogErrorOnce("Stick mesh renderer not found in the stick, the curve can't be shown.");
                    return;
                }

                // The renderer of the game is kept (but not rendered) : the game still uses it to set the skin of the stick,
                // to wind the tapes around its mesh, and to destroy its material when the stick is destroyed.
                // The curved stick is rendered by a child of it.
                MeshRenderer originalMeshRenderer = stickGameObject.GetComponent<MeshRenderer>();
                if (!originalMeshRenderer) {
                    LogErrorOnce("Stick mesh renderer not found in the stick, the curve can't be shown.");
                    return;
                }

                SkinnedMeshRenderer skinnedMeshRenderer = GetCurvedStickRenderer(stickGameObject);
                if (!skinnedMeshRenderer) {
                    GameObject curvedStickGameObject = new GameObject(CURVED_STICK_NAME) {
                        layer = stickGameObject.layer,
                    };
                    curvedStickGameObject.transform.SetParent(stickGameObject.transform, false);
                    AddCreatedGameObject(curvedStickGameObject);

                    skinnedMeshRenderer = curvedStickGameObject.AddComponent<SkinnedMeshRenderer>();
                    skinnedMeshRenderer.sharedMesh = DuplicateMesh(prefabSkinnedMeshRenderer.sharedMesh);
                    skinnedMeshRenderer.shadowCastingMode = originalMeshRenderer.shadowCastingMode;
                    skinnedMeshRenderer.receiveShadows = originalMeshRenderer.receiveShadows;
                    skinnedMeshRenderer.lightProbeUsage = originalMeshRenderer.lightProbeUsage;
                    skinnedMeshRenderer.reflectionProbeUsage = originalMeshRenderer.reflectionProbeUsage;
                    skinnedMeshRenderer.renderingLayerMask = originalMeshRenderer.renderingLayerMask;

                    // --- 1. Get the bone mapping ---
                    // Create a dictionary of the target skeleton's bones for efficient lookup
                    var boneMap = new Dictionary<string, Transform>();
                    var boneInfo = new Dictionary<string, BoneInfo>();
                    foreach (var t in prefabSkinnedMeshRenderer.rootBone.GetComponentsInChildren<Transform>()) {
                        boneMap[t.name] = t;
                        boneInfo[t.name] = new BoneInfo {
                            name = t.name,
                            localPosition = t.localPosition,
                            localRotation = t.localRotation,
                            localScale = t.localScale,
                        };
                    }

                    // Create the new bones array for the SkinnedMeshRenderer
                    Transform[] newBones = new Transform[prefabSkinnedMeshRenderer.bones.Length];
                    for (int i = 0; i < prefabSkinnedMeshRenderer.bones.Length; i++) {
                        string boneName = prefabSkinnedMeshRenderer.bones[i].name;
                        boneInfo[boneName].parentIndex = i;
                        if (boneMap.TryGetValue(boneName, out Transform mappedBone)) {
                            newBones[i] = UnityEngine.Object.Instantiate(mappedBone, mappedBone.position, mappedBone.rotation);
                        }
                        else {
                            Logging.LogError($"Could not find bone '{boneName}' in the target skeleton.");
                            foreach (Transform newBone in newBones) {
                                if (newBone)
                                    UnityEngine.Object.Destroy(newBone.gameObject);
                            }
                            UnityEngine.Object.Destroy(curvedStickGameObject);
                            return;
                        }
                    }

                    // Store the parent index for each bone
                    for (int i = 0; i < prefabSkinnedMeshRenderer.bones.Length; i++) {
                        Transform parent = prefabSkinnedMeshRenderer.bones[i].parent;
                        if (parent != null && boneMap.ContainsKey(parent.name))
                            newBones[i].SetParent(newBones.First(x => x.name.StartsWith(parent.name)), false);
                        else
                            newBones[i].SetParent(curvedStickGameObject.transform, false);

                        newBones[i].localPosition = boneInfo.Values.First(x => x.parentIndex == i).localPosition;
                        newBones[i].localRotation = boneInfo.Values.First(x => x.parentIndex == i).localRotation;
                        newBones[i].localScale = boneInfo.Values.First(x => x.parentIndex == i).localScale;
                    }

                    boneMap.Clear();
                    boneInfo.Clear();

                    skinnedMeshRenderer.bones = newBones;
                    skinnedMeshRenderer.rootBone = skinnedMeshRenderer.bones.First(x => x.name.StartsWith("Base"));

                    skinnedMeshRenderer.rootBone.SetParent(curvedStickGameObject.transform, false);
                }

                skinnedMeshRenderer.sharedMaterials = originalMeshRenderer.sharedMaterials;
                originalMeshRenderer.forceRenderingOff = true;

                // Set stick mesh values.
                SetTransformRotationForCurve(skinnedMeshRenderer, handedness, curve);

                // Set blade tape mesh.
                MeshFilter tapeMeshFilter = GetBladeTapeMeshFilter(stickMesh);
                if (!tapeMeshFilter) {
                    LogErrorOnce("Blade tape mesh not found in the stick, the blade tape can't be adjusted for the curve.");
                    return;
                }

                SetCurvedTapeClient(tapeMeshFilter, skinnedMeshRenderer);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(SetCurvedStickMagicClient)}.\n{ex}");
            }
        }

        /// <summary>
        /// Method that replaces the blade tape of the game by a skinned copy of it that uses the bones of the curved stick,
        /// so the tape follows the curve of the blade. (client-side)
        /// The renderer of the game is kept (but not rendered), because the game still winds the tape on it when the tape is changed.
        /// </summary>
        /// <param name="tapeMeshFilter">MeshFilter, MeshFilter of the blade tape of the game.</param>
        /// <param name="stickSkinnedMeshRenderer">SkinnedMeshRenderer, renderer of the curved stick.</param>
        private static void SetCurvedTapeClient(MeshFilter tapeMeshFilter, SkinnedMeshRenderer stickSkinnedMeshRenderer) {
            try {
                MeshRenderer tapeMeshRenderer = tapeMeshFilter.GetComponent<MeshRenderer>();
                if (!tapeMeshRenderer || !stickSkinnedMeshRenderer)
                    return;

                Transform curvedTapeTransform = tapeMeshFilter.transform.Find(CURVED_TAPE_NAME);
                SkinnedMeshRenderer curvedTapeRenderer = curvedTapeTransform ? curvedTapeTransform.GetComponent<SkinnedMeshRenderer>() : null;
                if (!curvedTapeRenderer) {
                    GameObject curvedTapeGameObject = new GameObject(CURVED_TAPE_NAME) {
                        layer = tapeMeshFilter.gameObject.layer,
                    };
                    curvedTapeGameObject.transform.SetParent(tapeMeshFilter.transform, false);
                    AddCreatedGameObject(curvedTapeGameObject);

                    curvedTapeRenderer = curvedTapeGameObject.AddComponent<SkinnedMeshRenderer>();
                    curvedTapeRenderer.shadowCastingMode = tapeMeshRenderer.shadowCastingMode;
                    curvedTapeRenderer.receiveShadows = tapeMeshRenderer.receiveShadows;
                    curvedTapeRenderer.lightProbeUsage = tapeMeshRenderer.lightProbeUsage;
                    curvedTapeRenderer.reflectionProbeUsage = tapeMeshRenderer.reflectionProbeUsage;
                    curvedTapeRenderer.renderingLayerMask = tapeMeshRenderer.renderingLayerMask;
                }

                // The game winds a new tape mesh every time the tape is changed, and has none when the blade has no tape.
                Mesh tapeMesh = tapeMeshFilter.sharedMesh;
                Mesh curvedTapeMesh = tapeMesh ? GetCurvedTapeMesh(tapeMesh, tapeMeshFilter.transform, stickSkinnedMeshRenderer) : null;
                if (!curvedTapeMesh) {
                    // No tape, or a tape that can't be curved : the renderer of the game is shown as is.
                    curvedTapeRenderer.sharedMesh = null;
                    curvedTapeRenderer.enabled = false;
                    tapeMeshRenderer.forceRenderingOff = false;
                    return;
                }

                // The curved tape is bound to the bones of the stick, so curving the stick curves both at the same time.
                curvedTapeRenderer.sharedMesh = curvedTapeMesh;
                curvedTapeRenderer.bones = stickSkinnedMeshRenderer.bones;
                curvedTapeRenderer.rootBone = stickSkinnedMeshRenderer.rootBone;
                curvedTapeRenderer.localBounds = stickSkinnedMeshRenderer.localBounds;
                curvedTapeRenderer.sharedMaterials = tapeMeshRenderer.sharedMaterials;
                curvedTapeRenderer.enabled = true;

                tapeMeshRenderer.forceRenderingOff = true;
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(SetCurvedTapeClient)}.\n{ex}");
            }
        }

        /// <summary>
        /// Function that returns a copy of a blade tape mesh wound by the game that is skinned on the bones of the curved stick.
        /// Every vertex of the tape gets the bone weights of the closest point of the surface of the stick, so the tape stays on the blade.
        /// The game shares its tape meshes between the sticks, so the copies are shared the same way.
        /// </summary>
        /// <param name="tapeMesh">Mesh, blade tape mesh wound by the game.</param>
        /// <param name="tapeTransform">Transform, transform of the blade tape of the game.</param>
        /// <param name="stickSkinnedMeshRenderer">SkinnedMeshRenderer, renderer of the curved stick.</param>
        /// <returns>Mesh, skinned copy of the tape mesh or null if it can't be made.</returns>
        private static Mesh GetCurvedTapeMesh(Mesh tapeMesh, Transform tapeTransform, SkinnedMeshRenderer stickSkinnedMeshRenderer) {
            if (_curvedTapeMeshes.TryGetValue(tapeMesh, out Mesh curvedTapeMesh) && curvedTapeMesh)
                return curvedTapeMesh;

            // Remove the copies of the tape meshes that the game has destroyed.
            foreach (KeyValuePair<Mesh, Mesh> destroyedTapeMesh in _curvedTapeMeshes.Where(x => !x.Key).ToList()) {
                if (destroyedTapeMesh.Value)
                    UnityEngine.Object.Destroy(destroyedTapeMesh.Value);
                _curvedTapeMeshes.Remove(destroyedTapeMesh.Key);
            }

            Mesh stickMesh = stickSkinnedMeshRenderer.sharedMesh;
            Transform[] bones = stickSkinnedMeshRenderer.bones;
            int rootBoneIndex = Array.IndexOf(bones, stickSkinnedMeshRenderer.rootBone);
            if (!stickMesh || rootBoneIndex < 0 || !tapeMesh.isReadable) {
                LogErrorOnce("The blade tape can't be read or the curved stick has no root bone, the blade tape can't follow the curve.");
                return null;
            }

            Matrix4x4[] bindposes = stickMesh.bindposes;
            Vector3[] stickVertices = stickMesh.vertices;
            BoneWeight[] stickBoneWeights = stickMesh.boneWeights;
            int[] stickTriangles = stickMesh.triangles;
            Vector3[] tapeVertices = tapeMesh.vertices;
            if (bindposes.Length != bones.Length || stickBoneWeights.Length != stickVertices.Length || stickTriangles.Length < 3 || tapeVertices.Length == 0) {
                LogErrorOnce("The curved stick mesh has no usable bone weights, the blade tape can't follow the curve.");
                return null;
            }

            // The root bone is never rotated by the curve, so it gives where the mesh of the stick is, whatever the curve currently is.
            Matrix4x4 stickMeshToWorld = bones[rootBoneIndex].localToWorldMatrix * bindposes[rootBoneIndex];
            Matrix4x4 tapeToStickMesh = stickMeshToWorld.inverse * tapeTransform.localToWorldMatrix;

            Vector3[] tapePoints = new Vector3[tapeVertices.Length];
            Bounds tapeBounds = new Bounds(tapeToStickMesh.MultiplyPoint3x4(tapeVertices[0]), Vector3.zero);
            for (int i = 0; i < tapeVertices.Length; i++) {
                tapePoints[i] = tapeToStickMesh.MultiplyPoint3x4(tapeVertices[i]);
                tapeBounds.Encapsulate(tapePoints[i]);
            }
            tapeBounds.Expand(0.1f);

            // Only the triangles of the stick that are near the tape are used, with a sphere around each one to skip the far ones quickly.
            List<int> nearTriangles = new List<int>();
            List<Vector3> nearCenters = new List<Vector3>();
            List<float> nearRadiuses = new List<float>();
            for (int pass = 0; pass < 2 && nearTriangles.Count == 0; pass++) {
                for (int i = 0; i + 2 < stickTriangles.Length; i += 3) {
                    Vector3 a = stickVertices[stickTriangles[i]];
                    Vector3 b = stickVertices[stickTriangles[i + 1]];
                    Vector3 c = stickVertices[stickTriangles[i + 2]];

                    // Second pass : no triangle near the tape, so all of them are used.
                    if (pass == 0) {
                        Bounds triangleBounds = new Bounds(a, Vector3.zero);
                        triangleBounds.Encapsulate(b);
                        triangleBounds.Encapsulate(c);
                        if (!triangleBounds.Intersects(tapeBounds))
                            continue;
                    }

                    Vector3 center = (a + b + c) / 3f;
                    nearTriangles.Add(i);
                    nearCenters.Add(center);
                    nearRadiuses.Add(Mathf.Sqrt(Mathf.Max((a - center).sqrMagnitude, Mathf.Max((b - center).sqrMagnitude, (c - center).sqrMagnitude))));
                }
            }

            BoneWeight[] tapeBoneWeights = new BoneWeight[tapeVertices.Length];
            int[] blendBones = new int[12];
            float[] blendWeights = new float[12];
            for (int i = 0; i < tapePoints.Length; i++) {
                Vector3 point = tapePoints[i];
                float closestSqrDistance = float.MaxValue;
                int closestTriangle = -1;
                float closestU = 0f, closestV = 0f, closestW = 0f;

                for (int j = 0; j < nearTriangles.Count; j++) {
                    float distanceToSphere = (point - nearCenters[j]).magnitude - nearRadiuses[j];
                    if (distanceToSphere > 0f && distanceToSphere * distanceToSphere >= closestSqrDistance)
                        continue;

                    int triangle = nearTriangles[j];
                    float sqrDistance = GetClosestPointOnTriangle(point, stickVertices[stickTriangles[triangle]], stickVertices[stickTriangles[triangle + 1]],
                        stickVertices[stickTriangles[triangle + 2]], out float u, out float v, out float w);

                    // Never true for a degenerate triangle, because its distance is not a number.
                    if (sqrDistance < closestSqrDistance) {
                        closestSqrDistance = sqrDistance;
                        closestTriangle = triangle;
                        closestU = u;
                        closestV = v;
                        closestW = w;
                    }
                }

                if (closestTriangle == -1) {
                    tapeBoneWeights[i] = new BoneWeight { boneIndex0 = rootBoneIndex, weight0 = 1f };
                    continue;
                }

                int blendCount = 0;
                AddBoneWeight(blendBones, blendWeights, ref blendCount, stickBoneWeights[stickTriangles[closestTriangle]], closestU);
                AddBoneWeight(blendBones, blendWeights, ref blendCount, stickBoneWeights[stickTriangles[closestTriangle + 1]], closestV);
                AddBoneWeight(blendBones, blendWeights, ref blendCount, stickBoneWeights[stickTriangles[closestTriangle + 2]], closestW);
                tapeBoneWeights[i] = GetBoneWeight(blendBones, blendWeights, blendCount, rootBoneIndex);
            }

            Matrix4x4[] tapeBindposes = new Matrix4x4[bindposes.Length];
            for (int i = 0; i < bindposes.Length; i++)
                tapeBindposes[i] = bindposes[i] * tapeToStickMesh;

            curvedTapeMesh = UnityEngine.Object.Instantiate(tapeMesh);
            curvedTapeMesh.name = CURVED_STICK_TAPE_MESH_NAME_PREFIX + new System.Random().Next(1000000);
            curvedTapeMesh.boneWeights = tapeBoneWeights;
            curvedTapeMesh.bindposes = tapeBindposes;

            _curvedTapeMeshes[tapeMesh] = curvedTapeMesh;
            return curvedTapeMesh;
        }

        /// <summary>
        /// Function that finds the closest point to a point on a triangle.
        /// </summary>
        /// <param name="p">Vector3, point to find the closest point for.</param>
        /// <param name="a">Vector3, first corner of the triangle.</param>
        /// <param name="b">Vector3, second corner of the triangle.</param>
        /// <param name="c">Vector3, third corner of the triangle.</param>
        /// <param name="u">Float, weight of the first corner in the closest point.</param>
        /// <param name="v">Float, weight of the second corner in the closest point.</param>
        /// <param name="w">Float, weight of the third corner in the closest point.</param>
        /// <returns>Float, squared distance between the point and the closest point. Not a number if the triangle is degenerate.</returns>
        private static float GetClosestPointOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out float u, out float v, out float w) {
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 ap = p - a;
            float d1 = Vector3.Dot(ab, ap);
            float d2 = Vector3.Dot(ac, ap);
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp);
            float d4 = Vector3.Dot(ac, bp);
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp);
            float d6 = Vector3.Dot(ac, cp);
            float va = d3 * d6 - d5 * d4;
            float vb = d5 * d2 - d1 * d6;
            float vc = d1 * d4 - d3 * d2;

            if (d1 <= 0f && d2 <= 0f) { // Closest to the first corner.
                u = 1f;
                v = 0f;
                w = 0f;
            }
            else if (d3 >= 0f && d4 <= d3) { // Closest to the second corner.
                u = 0f;
                v = 1f;
                w = 0f;
            }
            else if (vc <= 0f && d1 >= 0f && d3 <= 0f) { // Closest to the edge between the first and second corners.
                v = d1 / (d1 - d3);
                u = 1f - v;
                w = 0f;
            }
            else if (d6 >= 0f && d5 <= d6) { // Closest to the third corner.
                u = 0f;
                v = 0f;
                w = 1f;
            }
            else if (vb <= 0f && d2 >= 0f && d6 <= 0f) { // Closest to the edge between the first and third corners.
                w = d2 / (d2 - d6);
                u = 1f - w;
                v = 0f;
            }
            else if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) { // Closest to the edge between the second and third corners.
                w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                u = 0f;
                v = 1f - w;
            }
            else { // Closest to the inside of the triangle.
                float denominator = 1f / (va + vb + vc);
                v = vb * denominator;
                w = vc * denominator;
                u = 1f - v - w;
            }

            return (p - (a * u + b * v + c * w)).sqrMagnitude;
        }

        /// <summary>
        /// Method that adds the bones of a BoneWeight to a list of bones being blended.
        /// </summary>
        /// <param name="bones">Array of int, indexes of the bones being blended.</param>
        /// <param name="weights">Array of float, weights of the bones being blended.</param>
        /// <param name="count">Int, number of bones being blended.</param>
        /// <param name="boneWeight">BoneWeight, bones to add.</param>
        /// <param name="factor">Float, share of the BoneWeight in the blend.</param>
        private static void AddBoneWeight(int[] bones, float[] weights, ref int count, BoneWeight boneWeight, float factor) {
            AddBoneWeight(bones, weights, ref count, boneWeight.boneIndex0, boneWeight.weight0 * factor);
            AddBoneWeight(bones, weights, ref count, boneWeight.boneIndex1, boneWeight.weight1 * factor);
            AddBoneWeight(bones, weights, ref count, boneWeight.boneIndex2, boneWeight.weight2 * factor);
            AddBoneWeight(bones, weights, ref count, boneWeight.boneIndex3, boneWeight.weight3 * factor);
        }

        private static void AddBoneWeight(int[] bones, float[] weights, ref int count, int bone, float weight) {
            if (!(weight > 0f))
                return;

            for (int i = 0; i < count; i++) {
                if (bones[i] == bone) {
                    weights[i] += weight;
                    return;
                }
            }

            bones[count] = bone;
            weights[count++] = weight;
        }

        /// <summary>
        /// Function that makes a BoneWeight with the four heaviest bones of a list of bones being blended.
        /// </summary>
        /// <param name="bones">Array of int, indexes of the bones being blended.</param>
        /// <param name="weights">Array of float, weights of the bones being blended.</param>
        /// <param name="count">Int, number of bones being blended.</param>
        /// <param name="defaultBone">Int, index of the bone to use if there is no bone being blended.</param>
        /// <returns>BoneWeight, normalized weights of the four heaviest bones.</returns>
        private static BoneWeight GetBoneWeight(int[] bones, float[] weights, int count, int defaultBone) {
            // Put the four heaviest bones first.
            int keptCount = Math.Min(count, 4);
            float total = 0f;
            for (int i = 0; i < keptCount; i++) {
                int heaviest = i;
                for (int j = i + 1; j < count; j++) {
                    if (weights[j] > weights[heaviest])
                        heaviest = j;
                }

                (bones[i], bones[heaviest]) = (bones[heaviest], bones[i]);
                (weights[i], weights[heaviest]) = (weights[heaviest], weights[i]);
                total += weights[i];
            }

            if (keptCount == 0 || !(total > 0f))
                return new BoneWeight { boneIndex0 = defaultBone, weight0 = 1f };

            BoneWeight boneWeight = new BoneWeight { boneIndex0 = bones[0], weight0 = weights[0] / total };
            if (keptCount > 1) {
                boneWeight.boneIndex1 = bones[1];
                boneWeight.weight1 = weights[1] / total;
            }
            if (keptCount > 2) {
                boneWeight.boneIndex2 = bones[2];
                boneWeight.weight2 = weights[2] / total;
            }
            if (keptCount > 3) {
                boneWeight.boneIndex3 = bones[3];
                boneWeight.weight3 = weights[3] / total;
            }

            return boneWeight;
        }

        private static void SetCurvedStickMagicServer(GameObject gameObject, SkinnedMeshRenderer prefabSkinnedMeshRenderer, Configs.ClientConfig curve,
            string handedness) {
            try {
                SkinnedMeshRenderer skinnedMeshRenderer = null;
                bool replaceOldStick = false;
                try {
                    skinnedMeshRenderer = gameObject.GetComponent<SkinnedMeshRenderer>();
                    if (skinnedMeshRenderer == null)
                        replaceOldStick = true;
                }
                catch {
                    replaceOldStick = true;
                }

                MeshCollider meshCollider = gameObject.GetComponent<MeshCollider>();

                if (replaceOldStick) {
                    meshCollider.convex = true;

                    skinnedMeshRenderer = gameObject.AddComponent<SkinnedMeshRenderer>();
                    if (skinnedMeshRenderer.sharedMesh != null)
                        UnityEngine.GameObject.Destroy(skinnedMeshRenderer.sharedMesh);
                    skinnedMeshRenderer.sharedMesh = DuplicateMesh(prefabSkinnedMeshRenderer.sharedMesh);
                    skinnedMeshRenderer.updateWhenOffscreen = true;

                    // Create a dictionary of the target skeleton's bones for efficient lookup
                    Dictionary<string, Transform> boneMap = new Dictionary<string, Transform>();
                    Dictionary<string, BoneInfo> boneInfo = new Dictionary<string, BoneInfo>();

                    foreach (var t in prefabSkinnedMeshRenderer.rootBone.GetComponentsInChildren<Transform>()) {
                        boneMap[t.name] = t;
                        boneInfo[t.name] = new BoneInfo {
                            name = t.name,
                            localPosition = t.localPosition,
                            localRotation = t.localRotation,
                            localScale = t.localScale,
                        };
                    }

                    // Create the new bones array for the SkinnedMeshRenderer
                    Transform[] newBones = new Transform[prefabSkinnedMeshRenderer.bones.Length];
                    for (int i = 0; i < prefabSkinnedMeshRenderer.bones.Length; i++) {
                        string boneName = prefabSkinnedMeshRenderer.bones[i].name;
                        boneInfo[boneName].parentIndex = i;
                        if (boneMap.TryGetValue(boneName, out Transform mappedBone))
                            newBones[i] = UnityEngine.Object.Instantiate(mappedBone, mappedBone.position, mappedBone.rotation);
                        else {
                            Logging.LogError($"Could not find bone '{boneName}' in the target skeleton.");
                            return;
                        }
                    }

                    // Store the parent index for each bone
                    for (int i = 0; i < prefabSkinnedMeshRenderer.bones.Length; i++) {
                        Transform parent = prefabSkinnedMeshRenderer.bones[i].parent;
                        if (parent != null && boneMap.ContainsKey(parent.name))
                            newBones[i].SetParent(newBones.First(x => x.name.StartsWith(parent.name)), false);
                        else
                            newBones[i].SetParent(gameObject.transform, false);

                        newBones[i].localPosition = boneInfo.Values.First(x => x.parentIndex == i).localPosition;
                        newBones[i].localRotation = boneInfo.Values.First(x => x.parentIndex == i).localRotation;
                        newBones[i].localScale = boneInfo.Values.First(x => x.parentIndex == i).localScale;
                    }

                    skinnedMeshRenderer.bones = newBones;
                    skinnedMeshRenderer.rootBone = skinnedMeshRenderer.bones.First(x => x.name.StartsWith("Base"));

                    skinnedMeshRenderer.rootBone.SetParent(gameObject.transform, false);

                    // Remove old prefab gameObjects.
                    Transform baseClone = gameObject.transform.GetChild(0);
                    UnityEngine.GameObject.Destroy(baseClone.GetChild(0).gameObject);
                    Transform heelClone = baseClone.GetChild(2);
                    UnityEngine.GameObject.Destroy(heelClone.GetChild(0).gameObject);
                    Transform middleClone = heelClone.GetChild(1);
                    UnityEngine.GameObject.Destroy(middleClone.GetChild(0).gameObject);
                    Transform toeClone = middleClone.GetChild(1);
                    UnityEngine.GameObject.Destroy(toeClone.GetChild(0).gameObject);
                    Transform tipClone = toeClone.GetChild(1);
                    UnityEngine.GameObject.Destroy(tipClone.GetChild(0).gameObject);
                }

                // Set stick mesh values.
                SetTransformRotationForCurve(skinnedMeshRenderer, handedness, curve);

                Mesh oldColliderMesh = meshCollider.sharedMesh;
                Mesh colliderMesh = new Mesh {
                    name = CURVED_STICK_COLLIDER_MESH_NAME_PREFIX + new System.Random().Next(1000000),
                };
                skinnedMeshRenderer.BakeMesh(colliderMesh);
                meshCollider.sharedMesh = colliderMesh;

                // Only destroy a collider mesh this mod baked. The first time a stick is curved, its collider still holds
                // the mesh of the stick prefab, an asset shared by every stick spawned from that prefab: destroying it
                // takes the blade collision away from all of them until the server restarts. Another mod can also have put
                // the mesh of another stick here (MaxPractice did, with the blade mesh of the goalie stick prefab, which left
                // every goalie blade without collision).
                if (oldColliderMesh != null && oldColliderMesh != colliderMesh && oldColliderMesh.name.StartsWith(CURVED_STICK_COLLIDER_MESH_NAME_PREFIX))
                    UnityEngine.GameObject.Destroy(oldColliderMesh);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(SetCurvedStickMagicServer)}.\n{ex}");
            }
        }

        private static void SetTransformRotationForCurve(SkinnedMeshRenderer skinnedMeshRenderer, string handedness, Configs.ClientConfig curve) {
            try {
                Transform heelTransform = skinnedMeshRenderer.bones.First(x => x.name.StartsWith("Heel")).transform;
                heelTransform.localRotation = new Quaternion(
                    heelTransform.localRotation.x,
                    handedness == CurvedStickAsset.RIGHT ? curve.HeelCurveF / -2f : curve.HeelCurveF / 2f,
                    handedness == CurvedStickAsset.RIGHT ? curve.HeelCurveF : curve.HeelCurveF / -1,
                    heelTransform.localRotation.w);

                Transform middleTransform = skinnedMeshRenderer.bones.First(x => x.name.StartsWith("Middle")).transform;
                middleTransform.localRotation = new Quaternion(
                    middleTransform.localRotation.x,
                    handedness == CurvedStickAsset.RIGHT ? curve.MiddleCurveF / -2f : curve.MiddleCurveF / 2f,
                    handedness == CurvedStickAsset.RIGHT ? curve.MiddleCurveF : curve.MiddleCurveF / -1,
                    middleTransform.localRotation.w);

                Transform toeTransform = skinnedMeshRenderer.bones.First(x => x.name.StartsWith("Toe")).transform;
                toeTransform.localRotation = new Quaternion(
                    toeTransform.localRotation.x,
                    handedness == CurvedStickAsset.RIGHT ? curve.ToeCurveF / -2f : curve.ToeCurveF / 2f,
                    handedness == CurvedStickAsset.RIGHT ? curve.ToeCurveF : curve.ToeCurveF / -1,
                    toeTransform.localRotation.w);

                Transform tipTransform = skinnedMeshRenderer.bones.First(x => x.name.StartsWith("Tip")).transform;
                float tipYValue = handedness == CurvedStickAsset.RIGHT ? curve.TipCurveF / -2f : curve.TipCurveF / 2f;
                if (tipYValue > 0.5f)
                    tipYValue = 0.5f;
                tipTransform.localRotation = new Quaternion(
                    tipTransform.localRotation.x,
                    tipYValue,
                    handedness == CurvedStickAsset.RIGHT ? curve.TipCurveF : curve.TipCurveF / -1,
                    tipTransform.localRotation.w);
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(SetTransformRotationForCurve)}.\n{ex}");
            }
        }

        private static Mesh DuplicateMesh(Mesh sourceMesh) {
            Mesh targetMesh = new Mesh {
                name = CURVED_STICK_MESH_NAME_PREFIX + new System.Random().Next(1000000),
                vertices = sourceMesh.vertices,
                normals = sourceMesh.normals,
                tangents = sourceMesh.tangents,
                triangles = sourceMesh.triangles,
                uv = sourceMesh.uv,
                colors = sourceMesh.colors,
                subMeshCount = sourceMesh.subMeshCount,
                bindposes = sourceMesh.bindposes,
                boneWeights = sourceMesh.boneWeights,
            };

            for (int i = 0; i < targetMesh.subMeshCount; ++i)
                targetMesh.SetSubMesh(i, sourceMesh.GetSubMesh(i));

            return targetMesh;
        }

        private static void SendNewCurvedStickValues() {
            ClientConfig.Save();
            NetworkCommunication.SendData(
                Constants.NEW_CURVED_STICK_VALUES,
                FormatCurveStickForCommunication(ClientConfig),
                NetworkManager.ServerClientId,
                Constants.FROM_CLIENT_TO_SERVER,
                ClientConfig);
        }

        private static string FormatCurveStickForCommunication(Configs.ClientConfig config) {
            return $"{config.HeelCurve};{config.MiddleCurve};{config.ToeCurve};{config.TipCurve}";
        }

        /// <summary>
        /// Method called when the handedness of a player has changed.
        /// Used to mirror the curve of the stick of that player.
        /// </summary>
        /// <param name="message">PlayerHandednessChanged, content of the event.</param>
        private static void Event_OnPlayerHandednessChanged(PlayerHandednessChanged message) {
            try {
                Player player = message.Player;
                if (!player || player.IsReplay || player.OwnerClientId > REPLAY_PLAYER_OFFSET)
                    return;

                if (player.IsLocalPlayer)
                    SetCurvedStick(player, ClientConfig);
                else
                    SetCurvedStick(player, _playersCurve[player.OwnerClientId]);
            }
            catch (KeyNotFoundException) { }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_OnPlayerHandednessChanged)}.\n{ex}");
            }
        }

        /// <summary>
        /// Method called when the client has stopped on the client-side.
        /// Used to reset the config so that it doesn't carry over between servers.
        /// </summary>
        /// <param name="message">ClientStopped, content of the event.</param>
        public static void Event_OnClientStopped(ClientStopped message) {
            try {
                if (NetworkManager.Singleton == null || ServerFunc.IsDedicatedServer())
                    return;

                ServerConfig = new Configs.ServerConfig();

                _serverHasResponded = false;
                _askServerForStartupDataCount = 0;
            }
            catch (Exception ex) {
                Logging.LogError($"Error in {nameof(Event_OnClientStopped)}.\n{ex}");
            }
        }

        public static void AddClientChatMessage(string message) {
            ChatManager chatManager = GetChatManager();
            if (!chatManager) {
                Logging.LogError($"{nameof(ChatManager)} not found, can't add the chat message : {message}");
                return;
            }

            chatManager.AddChatMessage(ChatMessage.CreateSystem(message));
        }

        /// <summary>
        /// Function that returns the ChatManager of the game.
        /// The singletons of the game don't expose their instance anymore, so it has to be searched for.
        /// </summary>
        /// <returns>ChatManager, instance used by the game or null if there is none.</returns>
        private static ChatManager GetChatManager() {
            if (!_chatManager)
                _chatManager = UnityEngine.Object.FindAnyObjectByType<ChatManager>();

            return _chatManager;
        }

        /// <summary>
        /// Method that launches when the mod is being enabled.
        /// </summary>
        /// <returns>Bool, true if the mod successfully enabled.</returns>
        public bool OnEnable() {
            try {
                Logging.Log($"Enabling...", ServerConfig, true);

                if (Application.version != Constants.CURRENT_APPLICATION_VERSION)
                    Logging.LogWarning($"Server game version is {Application.version} and not {Constants.CURRENT_APPLICATION_VERSION} !");

                _harmony.PatchAll();

                Logging.Log($"Enabled.", ServerConfig, true);

                if (ServerFunc.IsDedicatedServer()) {
                    if (NetworkManager.Singleton != null && NetworkManager.Singleton.CustomMessagingManager != null) {
                        Logging.Log($"RegisterNamedMessageHandler {Constants.FROM_CLIENT_TO_SERVER}.", ServerConfig);
                        NetworkManager.Singleton.CustomMessagingManager.RegisterNamedMessageHandler(Constants.FROM_CLIENT_TO_SERVER, ReceiveData);
                        _hasRegisteredWithNamedMessageHandler = true;
                    }

                    Logging.Log("Setting server sided config.", ServerConfig, true);
                    ServerConfig = Configs.ServerConfig.ReadConfig();
                }
                else {
                    Logging.Log("Setting client sided config.", ServerConfig, true);
                    ClientConfig = Configs.ClientConfig.ReadConfig();
                }

                Logging.Log("Subscribing to events.", ServerConfig, true);

                if (ServerFunc.IsDedicatedServer()) {
                    EventManager.Subscribe<ClientConnectedToServer>(Event_OnClientConnectedToServer);
                    EventManager.Subscribe<ClientDisconnectedFromServer>(Event_OnClientDisconnectedFromServer);
                    EventManager.Subscribe<GameStateChanged>(Event_OnGameStateChanged);
                }
                else {
                    EventManager.Subscribe<ClientStopped>(Event_OnClientStopped);
                }

                EventManager.Subscribe<PlayerHandednessChanged>(Event_OnPlayerHandednessChanged);

                return true;
            }
            catch (Exception ex) {
                Logging.LogError($"Failed to enable.\n{ex}");
                return false;
            }
        }

        /// <summary>
        /// Method that launches when the mod is being disabled.
        /// </summary>
        /// <returns>Bool, true if the mod successfully disabled.</returns>
        public bool OnDisable() {
            try {
                Logging.Log("Unsubscribing from events.", ServerConfig, true);

                if (ServerFunc.IsDedicatedServer()) {
                    EventManager.Unsubscribe<ClientConnectedToServer>(Event_OnClientConnectedToServer);
                    EventManager.Unsubscribe<ClientDisconnectedFromServer>(Event_OnClientDisconnectedFromServer);
                    EventManager.Unsubscribe<GameStateChanged>(Event_OnGameStateChanged);
                }
                else {
                    EventManager.Unsubscribe<ClientStopped>(Event_OnClientStopped);
                }

                EventManager.Unsubscribe<PlayerHandednessChanged>(Event_OnPlayerHandednessChanged);

                _hasRegisteredWithNamedMessageHandler = false;
                _serverHasResponded = false;
                _askServerForStartupDataCount = 0;
                _playersCurve.Clear();
                _chatManager = null;
                RemoveCreatedGameObjects();
                foreach (Mesh curvedTapeMesh in _curvedTapeMeshes.Values) {
                    if (curvedTapeMesh)
                        UnityEngine.Object.Destroy(curvedTapeMesh);
                }
                _curvedTapeMeshes.Clear();
                lock (_loggedErrors)
                    _loggedErrors.Clear();

                try {
                    if (_curvedStickAsset != null)
                        _curvedStickAsset.DestroyGameObjects();
                }
                catch (Exception ex) {
                    Logging.LogError($"Failed {nameof(_curvedStickAsset)}.{nameof(_curvedStickAsset.DestroyGameObjects)} in {nameof(OnDisable)}.\n{ex}");
                }

                Logging.Log($"Disabling...", ServerConfig, true);

                _harmony.UnpatchSelf();

                Logging.Log($"Disabled.", ServerConfig, true);
                return true;
            }
            catch (Exception ex) {
                Logging.LogError($"Failed to disable.\n{ex}");
                return false;
            }
        }

        public static T GetPrivateField<T>(Type typeContainingField, object instanceOfType, string fieldName) {
            if (instanceOfType == null)
                return (T)typeContainingField.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static).GetValue(instanceOfType);
            else
                return (T)typeContainingField.GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(instanceOfType);
        }

        private class BoneInfo {
            public string name;
            public int parentIndex;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
        }
    }
}

using System;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Chat;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using UnityEngine;

namespace Undertow.Platform
{
    internal struct PlatformConfigRequestV1
    {
        internal byte Schema;
    }

    internal struct PlatformConfigReplyV1
    {
        internal byte[] Payload, Digest;

        internal static void Write(NetworkWriter writer, PlatformConfigReplyV1 reply)
        {
            int size = reply.Payload.Length;
            writer.WriteUInt16((ushort)size);
            writer.WriteBytes(reply.Payload, 0, size);
            writer.WriteBytes(reply.Digest, 0, 32);
        }

        internal static PlatformConfigReplyV1 Read(NetworkReader reader)
        {
            PlatformConfigReplyV1 reply = new PlatformConfigReplyV1();
            if (!reader.CanReadBytes(2)) return reply;
            int size = reader.ReadUInt16();
            if (size > PlatformConfiguration.MaxSnapshotBytes || !reader.CanReadBytes(size + 32)) return reply;
            reply.Payload = new byte[size];
            reply.Digest = new byte[32];
            reader.ReadBytes(reply.Payload, 0, size);
            reader.ReadBytes(reply.Digest, 0, 32);
            return reply;
        }
    }

    // Discover compatible hosts through the game's replicated mod-command catalogue before sending custom messages.
    internal sealed class PlatformConfigNetwork : MonoBehaviour
    {
        private const string Capability = "utconfig1";
        private MessageHandler hostHandler, clientHandler;
        private INetworkPlayer peer;
        private bool advertised, serializers;
        private float nextRequest, retryAfter;
        internal static bool Requested { get; private set; }
        internal static bool Rejected { get; private set; }

        internal static void Install()
        {
            GameObject service = new GameObject("Undertow.PlatformConfigNetwork");
            DontDestroyOnLoad(service);
            service.hideFlags = HideFlags.HideAndDontSave;
            service.AddComponent<PlatformConfigNetwork>();
        }

        private void Update()
        {
            bool inMatch = GameManager.gameState == GameState.Multiplayer;
            if (inMatch && Time.unscaledTime < retryAfter) return;
            try
            {
                NetworkManagerNuclearOption net = inMatch && NetworkManagerNuclearOption.IsLoaded
                    ? NetworkManagerNuclearOption.i : null;
                NetworkServer host = net != null && net.Server != null && net.Server.Active ? net.Server : null;
                NetworkClient client = net != null && host == null && net.Client != null && net.Client.IsConnected ? net.Client : null;
                Bind(host != null ? host.MessageHandler : null, client != null ? client.MessageHandler : null, client != null ? client.Player : null);
                if (peer == null || PlatformConfiguration.HostHash != null ||
                    Rejected || Time.unscaledTime < nextRequest) return;
                ChatCommandDescriptor descriptor;
                if (ChatCommandManager.i == null || !ChatCommandManager.i.TryGetModServerCommandDescriptor(Capability, out descriptor)) return;
                nextRequest = Time.unscaledTime + 2f;
                if (!Requested) UndertowPlugin.Log.LogInfo("Undertow: requesting the host platform configuration.");
                Requested = true;
                client.Send(new PlatformConfigRequestV1 { Schema = PlatformConfiguration.SchemaVersion }, Channel.Reliable);
            }
            catch (Exception ex)
            {
                // A scene or transport may retire between resolving it and sending. Re-discover on the next tick.
                retryAfter = Time.unscaledTime + 2f;
                UndertowPlugin.Log.LogWarning("Undertow: platform configuration sync will retry: " + ex.Message);
            }
        }

        private void Bind(MessageHandler host, MessageHandler client, INetworkPlayer connection)
        {
            if (!ReferenceEquals(peer, connection) || clientHandler != client)
            {
                PlatformConfiguration.ForgetHost();
                Requested = Rejected = false;
                nextRequest = 0f;
                peer = connection;
            }
            if (!serializers && (host != null || client != null))
            {
                MessagePacker.RegisterMessage<PlatformConfigRequestV1>();
                MessagePacker.RegisterMessage<PlatformConfigReplyV1>();
                Writer<PlatformConfigRequestV1>.Write = delegate(NetworkWriter w, PlatformConfigRequestV1 m) { w.WriteByte(m.Schema); };
                Reader<PlatformConfigRequestV1>.Read = delegate(NetworkReader r) { return new PlatformConfigRequestV1 { Schema = r.ReadByte() }; };
                Writer<PlatformConfigReplyV1>.Write = PlatformConfigReplyV1.Write;
                Reader<PlatformConfigReplyV1>.Read = PlatformConfigReplyV1.Read;
                serializers = true;
            }
            if (hostHandler != host)
            {
                if (hostHandler != null) hostHandler.UnregisterHandler<PlatformConfigRequestV1>();
                if (host != null)
                {
                    host.RegisterHandler<PlatformConfigRequestV1>(ReceiveRequest, false);
                    if (!advertised)
                    {
                        advertised = ChatCommands.RegisterServerCommand(Capability, "Undertow session platform configuration",
                            new ChatCommandCallback(Help), new ChatCommandArgument[0], PermissionLevel.Player, new string[0]);
                        if (!advertised) UndertowPlugin.Log.LogWarning("Undertow: cannot advertise the platform configuration protocol.");
                    }
                    UndertowPlugin.Log.LogInfo("Undertow: platform configuration server handler bound, advertised=" + advertised + ".");
                }
                hostHandler = host;
            }
            if (clientHandler != client)
            {
                if (clientHandler != null) clientHandler.UnregisterHandler<PlatformConfigReplyV1>();
                if (client != null)
                {
                    client.RegisterHandler<PlatformConfigReplyV1>(ReceiveReply, false);
                    UndertowPlugin.Log.LogInfo("Undertow: platform configuration client handler bound.");
                }
                clientHandler = client;
            }
        }

        private static ChatCommandResult Help(ChatCommandRequest request)
        {
            return ChatCommandResult.Ok("Undertow automatically synchronizes the host's platform settings for this session.");
        }

        private void ReceiveRequest(INetworkPlayer sender, PlatformConfigRequestV1 request)
        {
            if (hostHandler == null || sender == null || !sender.IsConnected || !sender.IsAuthenticated || !sender.SceneIsReady) return;
            // A zero-length snapshot is an explicit unsupported-schema response.
            byte[] bytes = request.Schema == PlatformConfiguration.SchemaVersion ? PlatformConfiguration.LocalBytes : new byte[0];
            sender.Send(new PlatformConfigReplyV1 { Payload = bytes, Digest = PlatformConfiguration.LocalDigest }, Channel.Reliable);
        }

        private void ReceiveReply(INetworkPlayer sender, PlatformConfigReplyV1 reply)
        {
            if (peer == null || !ReferenceEquals(peer, sender) || !Requested || Rejected || PlatformConfiguration.HostHash != null) return;
            Rejected = !PlatformConfiguration.AcceptHost(reply.Payload, reply.Digest);
            if (Rejected) UndertowPlugin.Log.LogWarning("Undertow: incompatible or incomplete host platform configuration.");
            else UndertowPlugin.Log.LogInfo("Undertow: applied session platform configuration " + PlatformConfiguration.HostHash +
                " (local " + PlatformConfiguration.EffectiveHash + ").");
        }

        private void OnDestroy()
        {
            Bind(null, null, null);
            PlatformConfiguration.ForgetHost();
            if (advertised) ChatCommands.UnregisterServerCommand(Capability);
            advertised = false;
        }
    }
}

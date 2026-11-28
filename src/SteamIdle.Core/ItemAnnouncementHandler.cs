using SteamKit2;
using SteamKit2.Internal;

namespace SteamIdle.Core;

/// <summary>
/// Steam avisa al cliente cuando llega un item nuevo al inventario (los cromos cuentan).
/// Sirve para actualizar los cromos apenas cae uno, sin esperar al refresco periodico.
/// </summary>
internal sealed class ItemAnnouncementHandler : ClientMsgHandler
{
    /// <summary>Cantidad de items nuevos sin ver que informa Steam.</summary>
    public event Action<uint>? Announced;

    public override void HandleMsg(IPacketMsg packetMsg)
    {
        if (packetMsg.MsgType != EMsg.ClientItemAnnouncements)
            return;
        var msg = new ClientMsgProtobuf<CMsgClientItemAnnouncements>(packetMsg);
        Announced?.Invoke(msg.Body.count_new_items);
    }
}

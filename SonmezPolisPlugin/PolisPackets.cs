using System.Numerics;
using AssettoServer.Network.ClientMessages;

namespace SonmezPolisPlugin;

// Oyuncu -> sunucu komutu. cmd: 0 merhaba, 1 davet (target + role + dist), 2 hazir (flag 1/0), 3 iptal / bitir
[OnlineEvent(Key = "sonmezPolisCmd")]
public class PolisCmdPacket : OnlineEvent<PolisCmdPacket>
{
    [OnlineEventField(Name = "cmd")] public byte Cmd;
    [OnlineEventField(Name = "target")] public byte Target;
    [OnlineEventField(Name = "role")] public byte Role;
    [OnlineEventField(Name = "flag")] public byte Flag;
    [OnlineEventField(Name = "dist")] public ushort Dist;
}

// Sunucu -> oyuncu durum. phase: 0 bosta, 1 davet/hazirlik, 2 yerlestirme, 3 aktif
// role: 1 polis, 2 suclu. msg: 0 yok, 1 yerlestirme zaman asimi, 2 rakip ayrildi, 3 rakip iptal etti,
// 4 rakip bitirdi, 5 mesgul, 6 yerlestirme basarisiz (uygulama/CSP eksik)
[OnlineEvent(Key = "sonmezPolisState")]
public class PolisStatePacket : OnlineEvent<PolisStatePacket>
{
    [OnlineEventField(Name = "phase")] public byte Phase;
    [OnlineEventField(Name = "partner")] public byte Partner;
    [OnlineEventField(Name = "role")] public byte Role;
    [OnlineEventField(Name = "myReady")] public byte MyReady;
    [OnlineEventField(Name = "partnerReady")] public byte PartnerReady;
    [OnlineEventField(Name = "goIn")] public byte GoIn;
    [OnlineEventField(Name = "msg")] public byte Msg;
    [OnlineEventField(Name = "dist")] public ushort Dist;
}

// Sunucu -> oyuncu: "hedef konumunu hesapla". mode: 1 polis (pit), 2 suclu (pit + dist ileride)
[OnlineEvent(Key = "sonmezPolisPlace")]
public class PolisPlacePacket : OnlineEvent<PolisPlacePacket>
{
    [OnlineEventField(Name = "mode")] public byte Mode;
    [OnlineEventField(Name = "pos")] public Vector3 Pos;
    [OnlineEventField(Name = "dist")] public ushort Dist;
}

// Oyuncu -> sunucu: hesaplanan hedef. ok = 0 ise hesaplanamadi
[OnlineEvent(Key = "sonmezPolisTarget")]
public class PolisTargetPacket : OnlineEvent<PolisTargetPacket>
{
    [OnlineEventField(Name = "ok")] public byte Ok;
    [OnlineEventField(Name = "pos")] public Vector3 Pos;
    [OnlineEventField(Name = "dir")] public Vector3 Dir;
}

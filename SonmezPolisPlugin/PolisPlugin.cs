using System.Numerics;
using AssettoServer.Network.ClientMessages;
using AssettoServer.Network.Tcp;
using AssettoServer.Server;
using Microsoft.Extensions.Hosting;

namespace SonmezPolisPlugin;

public class PolisPlugin : IHostedService
{
    private const byte None = 255;
    private const byte HeadStartSeconds = 5;      // teleporttan sonra HUD'da geri sayim
    private const int PlaceTimeoutMs = 6000;      // oyunculardan hedef konum bekleme suresi
    private const ushort MinDist = 100, MaxDist = 2000, DefaultDist = 400;

    private sealed class Player
    {
        public byte Id;
        public byte Partner = None;
        public byte Role;            // 1 polis, 2 suclu
        public bool Ready;
        public byte Phase;           // 0 bosta, 1 hazirlik, 2 yerlestirme, 3 aktif
        public ushort Dist = DefaultDist;
        public Vector3 Pit;          // oyuncunun pit/spawn konumu (baglaninca kaydedilir)
        public bool PitKnown;
        public bool HasTarget;
        public Vector3 TgtPos, TgtDir;
        public int RoundId;
    }

    private readonly EntryCarManager _entryCarManager;
    private readonly object _lock = new();
    private readonly Dictionary<byte, Player> _players = new();
    private int _roundCounter;

    public PolisPlugin(EntryCarManager entryCarManager,
        CSPClientMessageTypeManager cspClientMessageTypeManager)
    {
        _entryCarManager = entryCarManager;

        cspClientMessageTypeManager.RegisterOnlineEvent<PolisCmdPacket>(OnCmd);
        cspClientMessageTypeManager.RegisterOnlineEvent<PolisTargetPacket>(OnTarget);
        // sunucudan oyuncuya giden paketler de kayitli olmali (AssettoServer TeleportCarPacket'i de boyle kaydediyor)
        cspClientMessageTypeManager.RegisterOnlineEvent<PolisStatePacket>((_, _) => { });
        cspClientMessageTypeManager.RegisterOnlineEvent<PolisPlacePacket>((_, _) => { });
        _entryCarManager.ClientConnected += OnClientConnected;
        _entryCarManager.ClientDisconnected += OnClientDisconnected;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // ------------------------------------------------------------ baglanti
    private void OnClientConnected(ACTcpClient client, EventArgs args)
    {
        client.FirstUpdateSent += OnFirstUpdateSent;
    }

    // Oyuncunun pit (spawn) konumunu, oyuna girdikten kisa sure sonra kaydet
    private void OnFirstUpdateSent(ACTcpClient client, EventArgs args)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(4000);
            try
            {
                if (!client.IsConnected) return;
                var pos = client.EntryCar.Status.Position;
                if (!IsValid(pos) || pos == Vector3.Zero) return;
                lock (_lock)
                {
                    var p = Get(client.SessionId);
                    if (p.Phase == 0 || !p.PitKnown)
                    {
                        p.Pit = pos;
                        p.PitKnown = true;
                    }
                }
            }
            catch { /* oyuncu bu arada ayrilmis olabilir */ }
        });
    }

    private void OnClientDisconnected(ACTcpClient client, EventArgs args)
    {
        lock (_lock)
        {
            if (_players.TryGetValue(client.SessionId, out var me))
            {
                if (me.Partner != None) EndPair(me, 2, true);
                _players.Remove(client.SessionId);
            }
        }
    }

    // ------------------------------------------------------------ komutlar
    private void OnCmd(ACTcpClient client, PolisCmdPacket packet)
    {
        lock (_lock)
        {
            var me = Get(client.SessionId);
            switch (packet.Cmd)
            {
                case 0: // merhaba: durumu gonder (uygulama sunucuda eklenti oldugunu buradan anlar)
                    SendState(me, 0);
                    break;

                case 1: // davet
                {
                    if (me.Partner != None) { SendState(me, 5); return; }
                    var other = TryGetConnected(packet.Target);
                    if (other == null || other.SessionId == me.Id) { SendState(me, 0); return; }
                    var otherP = Get(other.SessionId);
                    if (otherP.Partner != None) { SendState(me, 5); return; }
                    if (packet.Role != 1 && packet.Role != 2) return;

                    var dist = Math.Clamp(packet.Dist == 0 ? DefaultDist : packet.Dist, MinDist, MaxDist);
                    me.Partner = otherP.Id; me.Role = packet.Role; me.Ready = false; me.Phase = 1; me.Dist = dist;
                    otherP.Partner = me.Id; otherP.Role = (byte)(packet.Role == 1 ? 2 : 1); otherP.Ready = false; otherP.Phase = 1; otherP.Dist = dist;
                    SendState(me, 0); SendState(otherP, 0);
                    other.SendChatMessage($"[POLIS MODU] {client.Name} seni {(otherP.Role == 1 ? "POLIS" : "SUCLU")} olarak davet etti. Oyun Modlari panelinden HAZIR'a bas.");
                    break;
                }

                case 2: // hazir
                {
                    if (me.Partner == None || me.Phase != 1) return;
                    me.Ready = packet.Flag != 0;
                    var other = Get(me.Partner);
                    SendState(me, 0); SendState(other, 0);
                    if (me.Ready && other.Ready) StartRound(me, other);
                    break;
                }

                case 3: // iptal / bitir
                    if (me.Partner != None) EndPair(me, me.Phase == 3 ? (byte)4 : (byte)3, true);
                    else SendState(me, 0);
                    break;
            }
        }
    }

    // ------------------------------------------------------------ tur baslatma
    private void StartRound(Player a, Player b)
    {
        var police = a.Role == 1 ? a : b;
        var crim = a.Role == 1 ? b : a;

        var polClient = TryGetConnected(police.Id);
        var crimClient = TryGetConnected(crim.Id);
        if (polClient == null || crimClient == null) { EndPair(a, 2, true); return; }

        // pit konumu: kayitli spawn konumu, yoksa polisin o anki konumu
        var pit = police.PitKnown ? police.Pit : polClient.EntryCar.Status.Position;
        if (!IsValid(pit)) { EndPair(a, 6, true); return; }

        var round = ++_roundCounter;
        a.Phase = b.Phase = 2; a.RoundId = b.RoundId = round;
        a.HasTarget = b.HasTarget = false;
        police.Pit = pit; police.PitKnown = true;
        SendState(a, 0); SendState(b, 0);

        polClient.SendPacket(new PolisPlacePacket { Mode = 1, Pos = pit, Dist = police.Dist });
        crimClient.SendPacket(new PolisPlacePacket { Mode = 2, Pos = pit, Dist = police.Dist });

        _ = Task.Run(async () =>
        {
            await Task.Delay(PlaceTimeoutMs);
            lock (_lock)
            {
                if (_players.TryGetValue(a.Id, out var pa) && pa.Phase == 2 && pa.RoundId == round)
                    EndPair(pa, 1, true);
            }
        });
    }

    private void OnTarget(ACTcpClient client, PolisTargetPacket packet)
    {
        lock (_lock)
        {
            if (!_players.TryGetValue(client.SessionId, out var me) || me.Phase != 2 || me.Partner == None) return;
            var other = Get(me.Partner);

            if (packet.Ok == 0 || !IsValid(packet.Pos) || !IsValid(packet.Dir))
            {
                EndPair(me, 6, true);
                return;
            }

            var police = me.Role == 1 ? me : other;
            var pit = police.Pit;
            var maxFromPit = me.Role == 1 ? 150f : police.Dist * 1.5f + 150f; // client'a tamamen guvenme
            if (Vector3.Distance(packet.Pos, pit) > maxFromPit) { EndPair(me, 6, true); return; }

            me.TgtPos = packet.Pos; me.TgtDir = packet.Dir; me.HasTarget = true;
            if (!other.HasTarget) return;

            // ikisi de hazir: ayni anda isinla
            var meClient = TryGetConnected(me.Id);
            var otherClient = TryGetConnected(other.Id);
            if (meClient == null || otherClient == null) { EndPair(me, 2, true); return; }

            meClient.SendTeleportCarPacket(me.TgtPos, me.TgtDir);
            otherClient.SendTeleportCarPacket(other.TgtPos, other.TgtDir);

            me.Phase = other.Phase = 3;
            SendState(me, 0, HeadStartSeconds);
            SendState(other, 0, HeadStartSeconds);
        }
    }

    // ------------------------------------------------------------ bitis
    private void EndPair(Player me, byte msgForPartner, bool notify)
    {
        var otherId = me.Partner;
        var other = otherId != None && _players.TryGetValue(otherId, out var o) ? o : null;

        Reset(me);
        if (other != null) Reset(other);

        if (notify)
        {
            // me: ya kendi iptali (3) ya da hata kodu; partner: sebep kodu
            SendState(me, msgForPartner is 2 or 3 or 4 ? (byte)0 : msgForPartner);
            if (other != null) SendState(other, msgForPartner);
        }
    }

    private static void Reset(Player p)
    {
        p.Partner = None; p.Role = 0; p.Ready = false; p.Phase = 0; p.HasTarget = false;
    }

    // ------------------------------------------------------------ yardimcilar
    private Player Get(byte id)
    {
        if (!_players.TryGetValue(id, out var p))
        {
            p = new Player { Id = id };
            _players[id] = p;
        }
        return p;
    }

    private ACTcpClient? TryGetConnected(byte id)
    {
        if (id >= _entryCarManager.EntryCars.Length) return null;
        var c = _entryCarManager.EntryCars[id].Client;
        return c is { IsConnected: true } ? c : null;
    }

    private void SendState(Player p, byte msg, byte goIn = 0)
    {
        var client = TryGetConnected(p.Id);
        if (client == null) return;
        var other = p.Partner != None && _players.TryGetValue(p.Partner, out var o) ? o : null;
        client.SendPacket(new PolisStatePacket
        {
            Phase = p.Phase,
            Partner = p.Partner,
            Role = p.Role,
            MyReady = (byte)(p.Ready ? 1 : 0),
            PartnerReady = (byte)(other is { Ready: true } ? 1 : 0),
            GoIn = goIn,
            Msg = msg,
            Dist = p.Dist,
        });
    }

    private static bool IsValid(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)
        && Math.Abs(v.X) < 100000 && Math.Abs(v.Y) < 100000 && Math.Abs(v.Z) < 100000;
}

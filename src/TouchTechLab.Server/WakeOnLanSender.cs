using System.Net;
using System.Net.Sockets;

namespace TouchTechLab.Server;

public static class WakeOnLanSender
{
    public static byte[] BuildMagicPacket(string macAddress)
    {
        string cleaned = macAddress.Replace(":", "").Replace("-", "").Replace(".", "").Trim();
        if (cleaned.Length != 12)
        {
            throw new ArgumentException($"Địa chỉ MAC không hợp lệ: '{macAddress}'.", nameof(macAddress));
        }

        byte[] macBytes = Convert.FromHexString(cleaned);
        byte[] packet = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;
        for (int i = 0; i < 16; i++)
        {
            Buffer.BlockCopy(macBytes, 0, packet, 6 + i * 6, 6);
        }
        return packet;
    }

    public static async Task SendAsync(string macAddress, string broadcastIp = "255.255.255.255", int port = 9, CancellationToken ct = default)
    {
        byte[] packet = BuildMagicPacket(macAddress);
        using var udp = new UdpClient { EnableBroadcast = true };
        var ep = new IPEndPoint(IPAddress.Parse(broadcastIp), port);
        await udp.SendAsync(packet, ep, ct).ConfigureAwait(false);
    }
}

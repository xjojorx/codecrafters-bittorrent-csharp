using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Web;
using System.Net;
using System.Runtime.InteropServices;
using System.Net.Sockets;

namespace CodeCrafters.BitTorrent;

internal class Program
{
    const string clientPeerId = "alskdjfhqpwoeiruzxno";
    private static async Task Main(string[] args)
    {
        // Parse arguments
        var (command, param) = args.Length switch
        {
            0 => throw new InvalidOperationException("Usage: your_program.sh <command> <param>"),
            1 => throw new InvalidOperationException("Usage: your_program.sh <command> <param>"),
            _ => (args[0], args[1])
        };

        // Parse command and act accordingly
        switch (command)
        {
            case "decode":
                {
                    var encodedValue = param;
                    var val = Bencode.Decode(encodedValue);
                    Console.WriteLine(val);
                }
                break;
            case "info":
                {
                    var torrent = ReadTorrentFile(param);
                    Console.WriteLine($"Tracker URL: {torrent.Announce}");
                    Console.WriteLine($"Length: {torrent.FileLength}");

                    var encoded = Bencode.Encode(new BtValue(torrent.Info));
                    string hash = Convert.ToHexStringLower(SHA1.HashData(encoded));
                    Console.WriteLine($"Info Hash: {hash}");
                    Console.WriteLine($"Piece Length: {torrent.PieceLength}");
                    Console.WriteLine($"Piece Hashes:");
                    foreach (var piece in torrent.PieceHashes)
                    {
                        Console.WriteLine(Convert.ToHexStringLower(piece));
                    }
                }
                break;
            case "peers":
                {
                    var torrent = ReadTorrentFile(param);
                    var peers = await GetPeers(torrent);

                    foreach (var peer in peers.Peers)
                    {
                        Console.WriteLine(peer);
                    }

                    break;
                }
            case "handshake":
                {
                    var reqPeer = args[2];

                    var torrent = ReadTorrentFile(param);
                    var peersResponse = await GetPeers(torrent);
                    var peer = peersResponse.Peers.First(p => p.ToString() == reqPeer);

                    string peerId = await Handshake(torrent, peer);
                    Console.WriteLine($"Peer ID: {peerId}");

                    break;
                }
            default:
                throw new InvalidOperationException($"Invalid command: {command}");
        }
    }


    private static Torrent ReadTorrentFile(string path)
    {
        ReadOnlySpan<byte> content = File.ReadAllBytes(path);

        var val = Bencode.Decode(content);
        if (!val.TryGetDictionary(out var dict))
        {
            throw new Exception("not a bencoded dictionary");
        }

        var res = new Torrent();
        res.Announce = dict["announce"].AsStr!;
        var info = dict["info"].AsDict!;
        res.Info = info;
        res.FileLength = info["length"].AsInt;
        res.fileName = info["name"].AsStr!;
        res.PieceLength = info["piece length"].AsInt;
        res.PieceHashes = info["pieces"].AsBytes!.Chunk(20).ToList();

        return res;
    }

    public static string BuildPeerRequestUrl(Torrent torrent)
    {
        var encoded = Bencode.Encode(new BtValue(torrent.Info));
        byte[] hash = SHA1.HashData(encoded);
        string infoHash = HttpUtility.UrlEncode(hash);
        string peerId = clientPeerId;
        int clientPort = 6881;
        int uploaded = 0;
        int downloaded = 0;
        long left = torrent.FileLength;
        int compact = 1;

        return $"{torrent.Announce}?info_hash={infoHash}&peer_id={peerId}&port={clientPort}&uploaded={uploaded}&downloaded={downloaded}&left={left}&compact={compact}";
    }
    public static async Task<PeersResponse> GetPeers(Torrent torrent)
    {
        var url = BuildPeerRequestUrl(torrent);
        using var http = new HttpClient();
        var res = await http.GetAsync(url);

        res.EnsureSuccessStatusCode();

        var encoded = await res.Content.ReadAsByteArrayAsync();
        var result = Bencode.Decode(encoded);
        if (!result.TryGetDictionary(out var dict))
        {
            throw new Exception("not a bencoded dictionary");
        }

        var interval = dict["interval"].AsInt;
        var peersStr = dict["peers"].AsBytes!;

        var peers = peersStr.Chunk(6).Select(b => Peer.FromBytes(b)).ToList();
        return new PeersResponse
        {
            Interval = interval,
            Peers = peers,
        };
    }

    private static async Task<string> Handshake(Torrent torrent, Peer peer)
    {
        byte[] msg;
        using (var sink = new MemoryStream(capacity: 68))
        {
            sink.WriteByte(19);
            sink.Write(Encoding.ASCII.GetBytes("BitTorrent protocol"));
            sink.Write(new byte[8]);

            var encoded = Bencode.Encode(new BtValue(torrent.Info));
            byte[] hash = SHA1.HashData(encoded);
            sink.Write(hash);
            sink.Write(Encoding.ASCII.GetBytes(clientPeerId));
            msg = sink.ToArray();
        }
        using TcpClient client = new();
        IPEndPoint endPoint = new(new IPAddress(peer.IP), peer.Port);
        await client.ConnectAsync(endPoint);

        await using NetworkStream stream = client.GetStream();
        await stream.WriteAsync(msg);

        Memory<byte> buff = new byte[1024];
        int received = await stream.ReadAsync(buff);
        var rec = buff.Span.Slice(0, received);

        var peerIdBytes = rec.Slice(48);
        // string peerId = Encoding.UTF8.GetString(peerIdBytes);
        string peerId = Convert.ToHexStringLower(peerIdBytes);

        return peerId;
    }


}

public struct Torrent
{
    public string Announce;
    public Dictionary<string, BtValue> Info;
    public Int64 FileLength;
    public string fileName;
    public Int64 PieceLength;
    public List<byte[]> PieceHashes;
}


public struct PeersResponse
{
    public long Interval { get; set; }
    public List<Peer> Peers { get; set; }
}
public struct Peer
{
    public uint IP { get; set; }
    public ushort Port { get; set; }

    public Peer(uint ip, ushort port)
    {
        IP = ip;
        Port = port;
    }

    public static Peer FromBytes(ReadOnlySpan<byte> bytes)
    {
        uint ip = BitConverter.ToUInt32(bytes.Slice(0, 4));
        var pbytes = bytes.Slice(4);
        ushort port = (ushort)((pbytes[0] << 8) | (pbytes[1]));
        return new Peer(ip, port);
    }

    public override string ToString()
    {
        Span<uint> ipspan = stackalloc uint[] { IP };
        ReadOnlySpan<byte> ip = MemoryMarshal.AsBytes(ipspan);

        return $"{ip[0]}.{ip[1]}.{ip[2]}.{ip[3]}:{Port}";
    }


}

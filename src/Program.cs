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
using System.Text.RegularExpressions;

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
            case "download_piece":
                {
                    string outPath = args[2];
                    string filePath = args[3];
                    int pieceIdx = int.Parse(args[4]);
                    var torrent = ReadTorrentFile(filePath);
                    var peersResponse = await GetPeers(torrent);
                    var peer = peersResponse.Peers.First();

                    var res = await DownloadPiece(torrent, peer, pieceIdx);
                    await File.WriteAllBytesAsync(outPath, res);
                    break;
                }
            case "download":
                {
                    string outPath = args[2];
                    string filePath = args[3];

                    var torrent = ReadTorrentFile(filePath);

                    await DownloadFile(torrent, outPath);

                    break;
                }
            case "magnet_parse":
                {
                    string link = param;
                    var magnet = ParseMagnet(link);
                    Console.WriteLine($"Tracker URL: {magnet.Announce}");
                    Console.WriteLine($"Info Hash: {magnet.InfoHash}");
                    break;
                }
            case "magnet_handshake":
                {
                    string link = param;
                    var magnet = ParseMagnet(link);
                    var peersResponse = await GetPeers(magnet);
                    var peer = peersResponse.Peers.First();

                    var (peerId, extensionId) = await Handshake(magnet, peer);
                    Console.WriteLine($"Peer ID: {peerId}");
                    Console.WriteLine($"Peer Metadata Extension ID: {extensionId}");

                    break;
                }
            case "magnet_info":
                {
                    string link = param;
                    // var magnet = ParseMagnet(link);
                    // var peersResponse = await GetPeers(magnet);
                    // var peer = peersResponse.Peers.First();

                    // var (peerId, extensionId) = await Handshake(magnet, peer);
                    // Torrent torrent = await MagnetTorrentInfo(magnet, peer);
                    Torrent torrent = await TorrentFromMagnetLink(link);

                    var encoded = Bencode.Encode(new BtValue(torrent.Info));
                    string hash = Convert.ToHexStringLower(SHA1.HashData(encoded));
                    Console.WriteLine($"Tracker URL: {torrent.Announce}");
                    Console.WriteLine($"Length: {torrent.FileLength}");
                    Console.WriteLine($"Info Hash: {hash}");
                    Console.WriteLine($"Piece Length: {torrent.PieceLength}");
                    Console.WriteLine($"Piece Hashes:");
                    foreach (var piece in torrent.PieceHashes)
                    {
                        Console.WriteLine(Convert.ToHexStringLower(piece));
                    }
                    break;
                }


            case "magnet_download_piece":
                {
                    string outPath = args[2];
                    string link = args[3];
                    int pieceIdx = int.Parse(args[4]);
                    var torrent = await TorrentFromMagnetLink(link);
                    var peersResponse = await GetPeers(torrent);
                    var peer = peersResponse.Peers.First();

                    var res = await DownloadPiece(torrent, peer, pieceIdx);
                    await File.WriteAllBytesAsync(outPath, res);
                    break;
                }
            case "magnet_download":
                {
                    string outPath = args[2];
                    string link = args[3];

                    var torrent = await TorrentFromMagnetLink(link);

                    await DownloadFile(torrent, outPath);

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
    public static string BuildPeerRequestUrl(Magnet magnet)
    {
        byte[] hash = Convert.FromHexString(magnet.InfoHash);
        string infoHash = HttpUtility.UrlEncode(hash);
        string peerId = clientPeerId;
        int clientPort = 6881;
        int uploaded = 0;
        int downloaded = 0;
        long left = 1;
        int compact = 1;

        return $"{magnet.Announce}?info_hash={infoHash}&peer_id={peerId}&port={clientPort}&uploaded={uploaded}&downloaded={downloaded}&left={left}&compact={compact}";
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

    private static byte[] BuildHandshake(Torrent torrent, bool setExtensions)
    {
        var encoded = Bencode.Encode(new BtValue(torrent.Info));
        byte[] hash = SHA1.HashData(encoded);
        var msg = BuildHandshake(hash, setExtensions);
        return msg;
    }
    private static byte[] BuildHandshake(Magnet magnet, bool setExtensions)
    {
        return BuildHandshake(Convert.FromHexString(magnet.InfoHash), setExtensions);
    }
    private static byte[] BuildHandshake(ReadOnlySpan<byte> hash, bool setExtensions)
    {
        byte[] msg;
        using (var sink = new MemoryStream(capacity: 68))
        {
            sink.WriteByte(19);
            sink.Write(Encoding.ASCII.GetBytes("BitTorrent protocol"));
            var reserved = new byte[8];
            if (setExtensions)
            {
                reserved[5] = 0x10;
            }
            sink.Write(reserved);

            // var encoded = Bencode.Encode(new BtValue(torrent.Info));
            // byte[] hash = SHA1.HashData(encoded);
            sink.Write(hash);
            sink.Write(Encoding.ASCII.GetBytes(clientPeerId));
            msg = sink.ToArray();
        }
        return msg;
    }

    private static async Task<string> Handshake(Torrent torrent, Peer peer)
    {

        using TcpClient client = await ConnectToPeer(peer);

        await using NetworkStream stream = client.GetStream();
        return await PerformHandshake(torrent, stream);
    }
    private static Task<string> PerformHandshake(Torrent torrent, Stream stream)
    {
        Memory<byte> buff = new byte[1024];
        return PerformHandshake(torrent, stream, buff);
    }
    private static async Task<string> PerformHandshake(Torrent torrent, Stream stream, Memory<byte> buffer)
    {
        var msg = BuildHandshake(torrent, false);
        await stream.WriteAsync(msg);
        var buff = new byte[68];
        int received = await stream.ReadAsync(buff);

        var peerIdBytes = new Span<byte>(buff).Slice(48);

        string peerId = Convert.ToHexStringLower(peerIdBytes);
        // Console.WriteLine(peerId);
        return peerId;
    }

    private static async Task<TcpClient> ConnectToPeer(Peer peer)
    {
        TcpClient client = new();
        try
        {
            IPEndPoint endPoint = new(new IPAddress(peer.IP), peer.Port);
            await client.ConnectAsync(endPoint);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<byte[]> DownloadPiece(Torrent torrent, Peer peer, int pieceIdx)
    {
        const int blockSize = 16 * 1024;
        using TcpClient client = await ConnectToPeer(peer);
        await using NetworkStream stream = client.GetStream();
        byte[] buff = new byte[blockSize * 2];
        Memory<byte> mem = new(buff);
        string peerId = await PerformHandshake(torrent, stream, buff);

        var msg = await ReadMessage(stream, buff);
        if (msg.Id != MessageId.BitField)
        {
            throw new Exception($"unexpected message of id {msg.Id}, expected bitfield (5)");
        }
        var payload = mem.Span.Slice(msg.PayloadStart, msg.PayloadLength);

        //send interested
        await SendMessage(stream, MessageId.Interested, Span<byte>.Empty);

        // wait for unchoke
        msg = await ReadMessage(stream, buff);
        if (msg.Id != MessageId.Unchoke)
        {
            throw new Exception($"unexpected message of id {msg.Id}, expected unchoke (1)");
        }
        payload = mem.Span.Slice(msg.PayloadStart, msg.PayloadLength);

        //for now, do sequential requests

        int pieceLength = (int)torrent.PieceLength;
        var pieces = Math.Ceiling(torrent.FileLength / (double)torrent.PieceLength);
        // Console.WriteLine($"{pieces} pieces");
        if (pieceIdx == pieces - 1)
        {
            var mod = torrent.FileLength % torrent.PieceLength;
            if (mod != 0)
            {
                pieceLength = (int)mod;
            }
        }
        int numBlocks = (int)(pieceLength / blockSize);
        if (pieceLength % blockSize != 0)
        {
            numBlocks++;
        }
        byte[] pieceBytes = new byte[pieceLength];
        Memory<byte> piece = new(pieceBytes);
        // Console.WriteLine($"Piece is {pieceLength} bytes");
        Memory<byte> requestPayload = new byte[4 + 4 + 4];
        for (int i = 0; i < numBlocks; i++)
        {
            // requestPayload.Clear();
            int blockOffset = blockSize * i;
            // Console.WriteLine($"Request block {i}/{numBlocks} offset {blockOffset} of a piece of length {pieceLength}");
            int blockLength = Math.Min(blockSize, piece.Length - blockOffset);
            IntToBytes(pieceIdx, requestPayload.Span.Slice(0, 4));
            IntToBytes(blockOffset, requestPayload.Span.Slice(4, 4));
            IntToBytes(blockLength, requestPayload.Span.Slice(8, 4));

            await SendMessage(stream, MessageId.Request, requestPayload);

            // wait for piece
            msg = await ReadMessage(stream, buff);
            if (msg.Id != MessageId.Piece)
            {
                throw new Exception($"unexpected message of id {msg.Id}, expected piece (7)");
            }
            payload = mem.Span.Slice(msg.PayloadStart, msg.PayloadLength);

            int receivedBlock = BytesToInt(payload.Slice(0, 4));
            int receivedOffset = BytesToInt(payload.Slice(4, 4));
            // Console.WriteLine($"piece index: {receivedBlock}, block begin: {receivedOffset}, payload_size: {payload.Length}");
            var content = payload.Slice(8);
            content.CopyTo(piece.Span.Slice(receivedOffset));
        }
        var result = piece.ToArray();
        var hash = SHA1.HashData(result);
        if (!hash.SequenceEqual(torrent.PieceHashes[pieceIdx]))
        {
            throw new Exception("hashes don't match");
        }
        return result;
    }
    private static async Task<PeerMessage> ReadMessage(Stream stream, byte[] buffer)
    {
        await stream.ReadExactlyAsync(buffer, 0, 4);
        var span = new Span<byte>(buffer);
        var len = BytesToInt(span.Slice(0, 4));
        // Console.WriteLine($"len: {len}");

        await stream.ReadExactlyAsync(buffer, 4, 1);
        var msgId = (MessageId)buffer[4];
        await stream.ReadExactlyAsync(buffer, 5, len - 1);
        return new PeerMessage(msgId, 5, len - 1);
    }

    public static ValueTask SendMessage(Stream stream, MessageId id, byte[] payload) => SendMessage(stream, id, new Memory<byte>(payload));
    public static ValueTask SendMessage(Stream stream, MessageId id, Memory<byte> payload) => SendMessage(stream, id, payload.Span);
    public static ValueTask SendMessage(Stream stream, MessageId id, ReadOnlySpan<byte> payload)
    {
        int len = payload.Length;
        var msg = new byte[4 + 1 + len];
        IntToBytes(len + 1, new Span<byte>(msg, 0, 4));
        msg[4] = (byte)id;
        payload.CopyTo(new Span<byte>(msg, 5, len));

        return stream.WriteAsync(msg);
    }

    private static int BytesToInt(ReadOnlySpan<byte> bytes)
    {
        int n = 0;
        for (int i = 0; i < Math.Min(bytes.Length, 4); i++)
        {
            n = (n << 8) | bytes[i];
        }
        return n;
    }
    private static void IntToBytes(int num, Span<byte> dest)
    {
        int n = num;
        for (int i = 3; i > 0; i--)
        {
            dest[i] = (byte)(n & 0xFF);
            n = n >> 8;
        }
    }

    private static async Task DownloadFile(Torrent torrent, string outPath)
    {
        var peersResponse = await GetPeers(torrent);

        var pieces = (int)Math.Ceiling(torrent.FileLength / (double)torrent.PieceLength);
        var piecePaths = Enumerable.Range(0, pieces).Select((p) => $"{outPath}.piece_{p}").ToArray();

        var q = new Queue<(int, string)>();
        foreach (var (i, path) in piecePaths.Index())
        {
            q.Enqueue((i, path));
        }
        var sem = new SemaphoreSlim(1, 1);

        try
        {
            //1 task per peer
            var tasks = new Task[peersResponse.Peers.Count];
            for (int i = 0; i < peersResponse.Peers.Count; i++)
            {
                int idx = i;
                tasks[idx] = Task.Run(async () =>
                {
                    var peer = peersResponse.Peers[idx];
                    while (q.Count > 0)
                    {
                        await sem.WaitAsync();
                        int pieceIdx;
                        string piecePath;
                        try
                        {
                            if (q.TryDequeue(out var item))
                            {
                                (pieceIdx, piecePath) = item;
                            }
                            else
                            {
                                break;
                            }
                        }
                        finally
                        {
                            sem.Release();
                        }

                        var piece = await DownloadPiece(torrent, peer, pieceIdx);
                        await File.WriteAllBytesAsync(piecePath, piece);
                    }
                });
            }
            await Task.WhenAll(tasks);

            // for (int i = 0; i < pieces; i++)
            // {
            //     var peer = peersResponse.Peers[i % peersResponse.Peers.Count];

            //     var piece = await DownloadPiece(torrent, peer, i);
            //     await File.WriteAllBytesAsync(piecePaths[i], piece);
            // }

            using (var sink = File.OpenWrite(outPath))
            {
                foreach (string filename in piecePaths)
                {
                    using (var src = new FileStream(filename, FileMode.Open))
                    {
                        await src.CopyToAsync(sink);
                    }
                }
            }


        }
        finally
        {
            foreach (string filename in piecePaths)
            {
                if (File.Exists(filename))
                {
                    File.Delete(filename);
                }
            }
        }

    }

    public static Magnet ParseMagnet(string magnetLink)
    {
        if (!magnetLink.StartsWith("magnet:"))
        {
            throw new Exception("Not a magnet link");
        }
        var match = Regex.Match(magnetLink, @"(\&|\?)([^&?=]+)=([^&?]+)");
        Dictionary<string, string> qryParams = new();
        while (match.Success)
        {
            string key = match.Groups[2].Value;
            string val = match.Groups[3].Value;
            // Console.WriteLine($"{key} -> {val}");
            qryParams[key] = val;

            match = match.NextMatch();
        }
        var res = new Magnet();
        res.InfoHash = HttpUtility.UrlDecode(qryParams["xt"].Substring(9));
        res.FileName = HttpUtility.UrlDecode(qryParams["dn"]);
        res.Announce = HttpUtility.UrlDecode(qryParams["tr"]);

        return res;
    }


    public static async Task<PeersResponse> GetPeers(Magnet magnet)
    {
        var url = BuildPeerRequestUrl(magnet);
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

    private static async Task<(string, int)> Handshake(Magnet magnet, Peer peer)
    {

        using TcpClient client = await ConnectToPeer(peer);

        await using NetworkStream stream = client.GetStream();
        return await PerformHandshake(magnet, stream);
    }
    private static Task<(string, int)> PerformHandshake(Magnet magnet, Stream stream)
    {
        Memory<byte> buff = new byte[1024];
        return PerformHandshake(magnet, stream, buff);
    }
    private static async Task<(string, int)> PerformHandshake(Magnet magnet, Stream stream, Memory<byte> buffer)
    {
        var handMsg = BuildHandshake(magnet, true);
        await stream.WriteAsync(handMsg);
        var buff = new byte[68];
        int received = await stream.ReadAsync(buff);

        var peerIdBytes = new Span<byte>(buff).Slice(48);

        var reserbytes = new Span<byte>(buff, 20, 8);

        bool supportExt = (reserbytes[5] & 0x10) > 0;
        string peerId = Convert.ToHexStringLower(peerIdBytes);

        var msgBuffer = new byte[4096];
        var mem = new Memory<byte>(msgBuffer);
        var msg = await ReadMessage(stream, msgBuffer);
        if (msg.Id != MessageId.BitField)
        {
            throw new Exception($"unexpected message of id {msg.Id}");
        }
        var payload = mem.Span.Slice(msg.PayloadStart, msg.PayloadLength);

        if (!supportExt)
        {
            // Console.WriteLine(peerId);
            return (peerId, -1);
        }
        // Console.WriteLine("supported");
        var dict = new Dictionary<string, BtValue>();
        dict["ut_metadata"] = new BtValue(1);
        dict["ut_pex"] = new BtValue(2);
        var extDict = new Dictionary<string, BtValue>();
        extDict["m"] = new(dict);
        var encoded = Bencode.Encode(new(extDict));
        var extPayload = new byte[encoded.Length + 1];
        extPayload[0] = 0; // extension handshake
        encoded.CopyTo(extPayload, 1);
        await SendMessage(stream, MessageId.Extension, new Memory<byte>(extPayload));
        // Console.WriteLine("Extension handshake sent");
        msg = await ReadMessage(stream, msgBuffer);
        if (msg.Id != MessageId.Extension)
        {
            throw new Exception($"unexpected message of id {msg.Id}, expected extension (20)");
        }
        payload = mem.Span.Slice(msg.PayloadStart, msg.PayloadLength);
        // Console.WriteLine("got ext response");
        if (payload[0] != 0)
        {
            throw new Exception("Not an extension handshake");
        }
        var encodedResponse = payload.Slice(1);
        var btValue = Bencode.Decode(encodedResponse);
        if (!btValue.TryGetDictionary(out var responseDict))
        {
            throw new Exception("Not a dictionary");
        }
        long extensionId = responseDict["m"].AsDict!["ut_metadata"].AsInt!;
        return (peerId, (int)extensionId);

    }
    private static async Task<Torrent> MagnetTorrentInfo(Magnet magnet, Peer peer)
    {
        using TcpClient client = await ConnectToPeer(peer);

        await using NetworkStream stream = client.GetStream();
        var (peerId, extensionId) = await PerformHandshake(magnet, stream);

        var reqDict = new Dictionary<string, BtValue>();
        reqDict["msg_type"] = new(0); //request
        reqDict["piece"] = new(0); //piece idx
        var dictBytes = Bencode.Encode(new(reqDict));
        byte[] reqPayload = new byte[dictBytes.Length + 1];
        reqPayload[0] = (byte)extensionId;
        dictBytes.CopyTo(reqPayload, 1);

        //send request extension message
        await SendMessage(stream, MessageId.Extension, reqPayload);
        // Console.WriteLine("sent extension request");

        var msgBuffer = new byte[4096];
        var mem = new Memory<byte>(msgBuffer);
        var msg = await ReadMessage(stream, msgBuffer);
        if (msg.Id != MessageId.Extension)
        {
            throw new Exception($"unexpected message of id {msg.Id}");
        }
        var payload = mem.Span.Slice(msg.PayloadStart, msg.PayloadLength);

        // if (payload[0] != extensionId)
        // {
        //     throw new Exception("extension id mismatch");
        // }
        var responseDict = Bencode.Decode(payload.Slice(1));

        int metadataSize = (int)responseDict.AsDict!["total_size"].AsInt!;
        var metadataBytes = payload.Slice(payload.Length - metadataSize);
        var info = Bencode.Decode(metadataBytes).AsDict!;

        Torrent res = new Torrent
        {
            Announce = magnet.Announce,
            FileLength = -1,
            fileName = magnet.FileName,
            PieceLength = -1,
            PieceHashes = [],
        };
        res.Info = info;
        // Console.WriteLine(JsonSerializer.Serialize(info));
        res.FileLength = info["length"].AsInt;
        res.fileName = info["name"].AsStr!;
        res.PieceLength = info["piece length"].AsInt;
        res.PieceHashes = info["pieces"].AsBytes!.Chunk(20).ToList();

        return res;
    }

    private static async Task<Torrent> TorrentFromMagnetLink(string link)
    {
        var magnet = ParseMagnet(link);
        var peersResponse = await GetPeers(magnet);
        var peer = peersResponse.Peers.First();

        var (peerId, extensionId) = await Handshake(magnet, peer);
        Torrent torrent = await MagnetTorrentInfo(magnet, peer);
        return torrent;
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

public enum MessageId : byte
{
    Unchoke = 1,
    Interested = 2,
    Unknown3 = 3,
    Unknown4 = 4,
    BitField = 5,
    Request = 6,
    Piece = 7,
    Extension = 20,
}

public struct PeerMessage(MessageId id, int start, int length)
{
    public int PayloadStart { get; set; } = start;
    public int PayloadLength { get; set; } = length;
    public MessageId Id { get; set; } = id;
}

public struct Magnet
{
    public string InfoHash { get; set; }
    public string FileName { get; set; }
    public string Announce { get; set; }
}

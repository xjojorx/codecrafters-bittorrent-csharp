using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace CodeCrafters.BitTorrent;

internal class Program
{
    private static void Main(string[] args)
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
            } break;
            case "info": {
                var torrent = ReadTorrentFile(param);
                Console.WriteLine($"Tracker URL: {torrent.Announce}");
                Console.WriteLine($"Length: {torrent.FileLength}");
            } break;
            default:
                throw new InvalidOperationException($"Invalid command: {command}");
        }
    }

    private static Torrent ReadTorrentFile(string path) {
        ReadOnlySpan<byte> content = File.ReadAllBytes(path);

        var val = Bencode.Decode(content);
        if(!val.TryGetDictionary(out var dict)) {
            throw new Exception("not a bencoded dictionary");
        }
        // Console.WriteLine(val);
        var res = new Torrent();
        res.Announce = dict["announce"].AsStr!;
        var info = dict["info"].AsDict!;
        res.FileLength = info["length"].AsInt;
        res.fileName = info["name"].AsStr!;
        res.fileName = info["piece length"].AsStr!;
        res.PieceHashes = info["pieces"].AsStr!.Chunk(40).Select(ca => ca.ToString()!).ToList();
        // Console.WriteLine(JsonSerializer.Serialize(res));

        return res;
    }
}

public struct Torrent {
    public string Announce;
    public Int64 FileLength;
    public string fileName;
    public Int64 PieceLength;
    public List<string> PieceHashes;
}


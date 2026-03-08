

using System.Text;
using System.Text.Json;

namespace CodeCrafters.BitTorrent;

public static class Bencode {
    public static BtValue Decode(string encodedValue) {
        return Decode(Encoding.UTF8.GetBytes(encodedValue));
    }
    public static BtValue Decode(ReadOnlySpan<byte> encodedValue) {
        var (res, _) = DoDecode(encodedValue); 
        return res;
    }

    private static (BtValue, int) DoDecode(ReadOnlySpan<byte> encodedValue)
    {
        // Console.WriteLine($"Decoding '{encodedValue}'");
        switch ((char)encodedValue[0])
        {
            case var c when char.IsDigit(c):
            {
                var colonIndex = encodedValue.IndexOf((byte)':');
                if (colonIndex == -1)
                {
                    throw new InvalidOperationException($"Invalid encoded value: missing colon");
                }
                var strLength = int.Parse(encodedValue[..colonIndex]);
                string strValue = Encoding.UTF8.GetString(encodedValue.Slice(colonIndex + 1, strLength));
                // Console.WriteLine(JsonSerializer.Serialize(strValue));
                return (new BtValue(strValue), colonIndex + 1 + strLength);
            } break;
            case 'i': {
                var end = encodedValue.IndexOf((byte)'e');
                if(end == -1){
                    throw new InvalidOperationException($"Invalid encoded value: missing end marker");
                }
                var num = Int64.Parse(Encoding.UTF8.GetString(encodedValue.Slice(1,end-1)));
                // Console.WriteLine(JsonSerializer.Serialize(num));
                return (new BtValue(num), end+1);
            }break;
            case 'l':{
                var list = new List<BtValue>(16);
                var idx = 1;
                while(encodedValue[idx] != 'e') {
                    var (item, next) = DoDecode(encodedValue.Slice(idx));
                    list.Add(item);
                    idx += next;
                }

                return (new BtValue(list), idx+1);
            } break;
            case 'd': {
                var dict = new Dictionary<string, BtValue>();
                var idx = 1;
                while(encodedValue[idx] != 'e') {
                    var (val, next) = DoDecode(encodedValue.Slice(idx));
                    if(!val.TryGetString(out var key)) {
                        throw new Exception("keys must be strings");
                    }
                    idx += next;
                    (val, next) = DoDecode(encodedValue.Slice(idx));
                    dict.Add(key, val);
                    idx += next;
                }

                return (new BtValue(dict), idx+1);
            }
            default:
                throw new InvalidOperationException($"Invalid encoded value: {(char)encodedValue[0]}");
        }
    }

}

public struct BtValue {

    public BtKind Kind{get;set;}
    public string? AsStr{get;set;}
    public Int64 AsInt{get;set;}
    public List<BtValue>? AsList{get;set;}
    public Dictionary<string, BtValue>? AsDict{get;set;}

    public BtValue(string str){
        Kind = BtKind.String;
        AsStr = str;
    }
    public BtValue(Int64 val){
        Kind = BtKind.Int;
        AsInt = val;
    }
    public BtValue(List<BtValue> val){
        Kind = BtKind.List;
        AsList = val;
    }
    public BtValue(Dictionary<string, BtValue> val){
        Kind = BtKind.Dictionary;
        AsDict = val;
    }

    public bool TryGetString(out string val) {
        val = AsStr!;
        return Kind == BtKind.String;
    }
    public bool TryGetInt(out Int64 val) {
        val = AsInt;
        return Kind == BtKind.Int;
    }
    public bool TryGetList(out List<BtValue> val) {
        val = AsList!;
        return Kind == BtKind.List;
    }
    public bool TryGetDictionary(out Dictionary<string, BtValue> val) {
        val = AsDict!;
        return Kind == BtKind.Dictionary;
    }

    public override string ToString() {
        switch(Kind) {
            case BtKind.String: return JsonSerializer.Serialize(AsStr);
            case BtKind.Int: return JsonSerializer.Serialize(AsInt);
            case BtKind.List: {
                var sb = new StringBuilder("[");
                sb.Append(String.Join(",", AsList!.Select(it => it.ToString())));
                sb.Append("]");
                return sb.ToString();
            }
            case BtKind.Dictionary: {
                var sb = new StringBuilder("{");

                var vals = new List<string>(capacity: AsDict!.Count);

                foreach (var key in AsDict!.Keys.Order())
                {
                   var val = AsDict[key];
                   vals.Add($"\"{key}\":{val}");
                }
                sb.Append(string.Join(',', vals));
                
                sb.Append("}");
                return sb.ToString();
            }
            default: 
                throw new Exception("unexpected type");
        }
    }
}

public enum BtKind: byte {
    String,
    Int,
    List,
    Dictionary,
}


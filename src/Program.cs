using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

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
        if (command == "decode")
        {
            var encodedValue = param;
            var (val, _) = Decode(encodedValue);
            Console.WriteLine(val);
        }
        else
        {
            throw new InvalidOperationException($"Invalid command: {command}");
        }
    }

    private static (BtValue, int) Decode(ReadOnlySpan<char> encodedValue)
    {
        // Console.WriteLine($"Decoding '{encodedValue}'");
        switch (encodedValue[0])
        {
            case var c when char.IsDigit(c):
            {
                var colonIndex = encodedValue.IndexOf(':');
                if (colonIndex == -1)
                {
                    throw new InvalidOperationException($"Invalid encoded value: {encodedValue}");
                }
                var strLength = int.Parse(encodedValue[..colonIndex]);
                string strValue = encodedValue.Slice(colonIndex + 1, strLength).ToString();
                // Console.WriteLine(JsonSerializer.Serialize(strValue));
                return (new BtValue(strValue), colonIndex + 1 + strLength);
            } break;
            case 'i': {
                var end = encodedValue.IndexOf('e');
                if(end == -1){
                    throw new InvalidOperationException($"Invalid encoded value: {encodedValue}");
                }
                var num = Int64.Parse(encodedValue.Slice(1,end-1));
                // Console.WriteLine(JsonSerializer.Serialize(num));
                return (new BtValue(num), end+1);
            }break;
            case 'l':{
                var list = new List<BtValue>(16);
                var idx = 1;
                while(encodedValue[idx] != 'e') {
                    var (item, next) = Decode(encodedValue.Slice(idx));
                    list.Add(item);
                    idx += next;
                }

                return (new BtValue(list), idx+1);
            } break;
            case 'd': {
                var dict = new Dictionary<string, BtValue>();
                var idx = 1;
                while(encodedValue[idx] != 'e') {
                    var (val, next) = Decode(encodedValue.Slice(idx));
                    if(val.Kind != BtKind.String) {
                        throw new Exception("keys must be strings");
                    }
                    var key = val.AsStr;
                    idx += next;
                    (val, next) = Decode(encodedValue.Slice(idx));
                    dict.Add(key, val);
                    idx += next;
                }

                return (new BtValue(dict), idx+1);
            }
            default:
                throw new InvalidOperationException($"Invalid encoded value: {encodedValue}");
        }
    }

}

public struct BtValue {

    public BtKind Kind{get;set;}
    public string AsStr{get;set;}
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

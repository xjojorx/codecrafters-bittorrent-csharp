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
            // You can use print statements as follows for debugging, they'll be visible when running tests.
            Console.Error.WriteLine("Logs from your program will appear here!");

            var encodedValue = param;
            Decode(encodedValue);
        }
        else
        {
            throw new InvalidOperationException($"Invalid command: {command}");
        }
    }

    private static void Decode(string encodedValue)
    {
        switch (encodedValue[0])
        {
            case var c when char.IsDigit(c):
            {
                var str = DecodeString(encodedValue);
                Console.WriteLine(JsonSerializer.Serialize(str));
            } break;
            case 'i': {
                var end = encodedValue.IndexOf('e');
                if( end == -1){
                    throw new InvalidOperationException("Invalid encoded value: " + encodedValue);
                }
                var num = Int64.Parse(encodedValue.Substring(1,end-1));
                Console.WriteLine(JsonSerializer.Serialize(num));
            }break;
            default:
                throw new InvalidOperationException("Unhandled encoded value: " + encodedValue);
        }
    }

    private static string DecodeString(string encodedValue)
    {
        var colonIndex = encodedValue.IndexOf(':');
        if (colonIndex != -1)
        {
            var strLength = int.Parse(encodedValue[..colonIndex]);
            var strValue = encodedValue.Substring(colonIndex + 1, strLength);
            return strValue;
        }
        else
        {
            throw new InvalidOperationException("Invalid encoded value: " + encodedValue);
        }
    }
}

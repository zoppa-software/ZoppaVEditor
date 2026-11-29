using System.Globalization;
using System.Text;

if (args.Length != 1 || args[0] is "-h" or "--help")
{
    Console.Error.WriteLine("Usage: ZoppaVEditor <file>");
    return args.Length == 1 ? 0 : 1;
}

if (Console.IsInputRedirected || Console.IsOutputRedirected)
{
    Console.Error.WriteLine("An interactive console is required.");
    return 1;
}

try
{
    new Editor(args[0]).Run();
    return 0;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or DecoderFallbackException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

internal sealed class Editor
{
    private readonly string path;
    private readonly List<string> lines = new();
    private readonly List<string> separators = new();
    private readonly bool hasBom;
    private readonly string newline;
    private string savedText;
    private int row;
    private int column;
    private int top;
    private int left;
    private bool insertMode;
    private bool pendingDelete;
    private bool running = true;
    private string message = "";

    public Editor(string path)
    {
        this.path = path;
        var bytes = File.Exists(path) ? File.ReadAllBytes(path) : Array.Empty<byte>();
        hasBom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        savedText = new UTF8Encoding(false, true).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
        int start = 0;
        for (int i = 0; i < savedText.Length; i++)
        {
            if (savedText[i] != '\n') continue;
            bool crlf = i > start && savedText[i - 1] == '\r';
            lines.Add(savedText[start..(crlf ? i - 1 : i)]);
            separators.Add(crlf ? "\r\n" : "\n");
            start = i + 1;
        }
        lines.Add(savedText[start..]);
        newline = separators.FirstOrDefault() ?? Environment.NewLine;
    }

    public void Run()
    {
        bool previousControlC = Console.TreatControlCAsInput;
        Console.TreatControlCAsInput = true;
        try
        {
            while (running)
            {
                Draw();
                var key = Console.ReadKey(true);
                message = "";
                if (insertMode) Insert(key);
                else Normal(key);
            }
        }
        finally
        {
            Console.TreatControlCAsInput = previousControlC;
            Console.SetCursorPosition(Console.WindowLeft, Console.WindowTop + Console.WindowHeight - 1);
            Console.WriteLine();
        }
    }

    private string Text()
    {
        var result = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            result.Append(lines[i]);
            if (i < separators.Count) result.Append(separators[i]);
        }
        return result.ToString();
    }

    private void Normal(ConsoleKeyInfo key)
    {
        if (key.Key == ConsoleKey.Escape) { pendingDelete = false; return; }
        if (pendingDelete && key.KeyChar == 'd')
        {
            if (lines.Count > 1)
            {
                lines.RemoveAt(row);
                separators.RemoveAt(Math.Min(row, separators.Count - 1));
                row = Math.Min(row, lines.Count - 1);
            }
            else lines[0] = "";
            ClampColumn();
            pendingDelete = false;
            return;
        }
        pendingDelete = false;
        switch (key.KeyChar)
        {
            case 'h': MoveLeft(); break;
            case 'l': MoveRight(); break;
            case 'k': MoveVertical(-1); break;
            case 'j': MoveVertical(1); break;
            case 'i': insertMode = true; break;
            case 'a':
                if (column < lines[row].Length) column = NextColumn(lines[row], column);
                insertMode = true;
                break;
            case 'o':
                lines.Insert(row + 1, "");
                separators.Insert(row, newline);
                row++;
                column = 0;
                insertMode = true;
                break;
            case 'x':
                if (column < lines[row].Length) lines[row] = lines[row].Remove(column, NextColumn(lines[row], column) - column);
                ClampColumn();
                break;
            case 'd': pendingDelete = true; break;
            case ':': Command(); break;
            default:
                switch (key.Key)
                {
                    case ConsoleKey.LeftArrow: MoveLeft(); break;
                    case ConsoleKey.RightArrow: MoveRight(); break;
                    case ConsoleKey.UpArrow: MoveVertical(-1); break;
                    case ConsoleKey.DownArrow: MoveVertical(1); break;
                }
                break;
        }
    }

    private void Insert(ConsoleKeyInfo key)
    {
        switch (key.Key)
        {
            case ConsoleKey.Escape:
                insertMode = false;
                if (column > 0) column = PreviousColumn(lines[row], column);
                break;
            case ConsoleKey.LeftArrow: MoveLeft(); break;
            case ConsoleKey.RightArrow: MoveRight(); break;
            case ConsoleKey.UpArrow: MoveVertical(-1); break;
            case ConsoleKey.DownArrow: MoveVertical(1); break;
            case ConsoleKey.Enter:
                string tail = lines[row][column..];
                lines[row] = lines[row][..column];
                lines.Insert(row + 1, tail);
                separators.Insert(row, newline);
                row++;
                column = 0;
                break;
            case ConsoleKey.Tab:
                lines[row] = lines[row].Insert(column++, "\t");
                break;
            case ConsoleKey.Backspace:
                if (column > 0)
                {
                    int previous = PreviousColumn(lines[row], column);
                    lines[row] = lines[row].Remove(previous, column - previous);
                    column = previous;
                }
                else if (row > 0)
                {
                    column = lines[row - 1].Length;
                    lines[row - 1] += lines[row];
                    lines.RemoveAt(row);
                    separators.RemoveAt(--row);
                }
                break;
            default:
                if (!char.IsControl(key.KeyChar))
                {
                    lines[row] = lines[row].Insert(column, key.KeyChar.ToString());
                    column++;
                }
                break;
        }
    }

    private static int NextColumn(string line, int index) =>
        index < line.Length ? index + StringInfo.GetNextTextElement(line, index).Length : index;

    private static int PreviousColumn(string line, int index)
    {
        int previous = 0;
        foreach (int position in StringInfo.ParseCombiningCharacters(line))
        {
            if (position >= index) break;
            previous = position;
        }
        return previous;
    }

    private void ClampColumn()
    {
        int limit = insertMode ? lines[row].Length : PreviousColumn(lines[row], lines[row].Length);
        column = Math.Min(column, limit);
        if (column < lines[row].Length && column > 0)
        {
            int previous = PreviousColumn(lines[row], column);
            if (NextColumn(lines[row], previous) != column) column = previous;
        }
    }

    private void MoveLeft() => column = PreviousColumn(lines[row], column);
    private void MoveRight()
    {
        int next = NextColumn(lines[row], column);
        if (insertMode || next < lines[row].Length) column = next;
    }
    private void MoveVertical(int amount)
    {
        row = Math.Clamp(row + amount, 0, lines.Count - 1);
        ClampColumn();
    }

    private void Command()
    {
        var command = new StringBuilder();
        while (true)
        {
            message = ":" + command;
            Draw();
            var key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Escape) { message = ""; return; }
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace && command.Length > 0) command.Length--;
            else if (!char.IsControl(key.KeyChar)) command.Append(key.KeyChar);
        }

        string text = command.ToString();
        if (text is "w" or "wq")
        {
            try
            {
                string contents = Text();
                var encoding = new UTF8Encoding(hasBom, true);
                encoding.GetByteCount(contents);
                Save(contents, encoding);
                savedText = contents;
                message = "Written";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                message = ex.Message;
                return;
            }
        }
        if (text == "q!" || (text is "q" or "wq" && Text() == savedText)) running = false;
        else if (text == "q") message = "Unsaved changes (use :q! to discard)";
        else if (text is not "w" and not "wq") message = "Unknown command";
    }

    private void Save(string contents, Encoding encoding)
    {
        string destination = Path.GetFullPath(path);
        if (File.Exists(destination))
            destination = File.ResolveLinkTarget(destination, true)?.FullName ?? destination;
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        bool created = false;
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temporary, options))
            {
                created = true;
                using var writer = new StreamWriter(stream, encoding);
                writer.Write(contents);
            }
            if (File.Exists(destination))
            {
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temporary, File.GetUnixFileMode(destination));
                File.Replace(temporary, destination, null);
            }
            else File.Move(temporary, destination);
        }
        finally
        {
            if (created && File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private void Draw()
    {
        int width = Math.Max(1, Console.WindowWidth - 1);
        int height = Math.Max(1, Console.WindowHeight - 1);
        int windowLeft = Console.WindowLeft;
        int windowTop = Console.WindowTop;
        if (row < top) top = row;
        if (row >= top + height) top = row - height + 1;
        string current = lines[row];
        if (column < left || left > current.Length) left = column;
        if (left > 0 && left < current.Length)
        {
            int previous = PreviousColumn(current, left);
            if (NextColumn(current, previous) != left) left = previous;
        }
        while (left < column && DisplayWidth(current[left..column]) >= width)
            left = NextColumn(current, left);
        for (int i = 0; i < height; i++)
        {
            Console.SetCursorPosition(windowLeft, windowTop + i);
            string line = top + i < lines.Count ? lines[top + i] : "~";
            string visible = left < line.Length ? line[left..] : "";
            WritePadded(visible, width);
        }
        Console.SetCursorPosition(windowLeft, windowTop + height);
        string status = message.Length > 0 ? message : insertMode ? "-- INSERT --" : $"{path}{(Text() != savedText ? " [+]" : "")}";
        WritePadded(status, width);
        Console.SetCursorPosition(windowLeft + Math.Min(DisplayWidth(current[left..column]), width - 1), windowTop + row - top);
    }

    private static int ElementWidth(string element)
    {
        if (!Rune.TryGetRuneAt(element, 0, out var rune)) return 1;
        int value = rune.Value;
        if (Rune.IsControl(rune)) return 1;
        return value is >= 0x1100 and <= 0x115f or >= 0x2329 and <= 0x232a
            or >= 0x2e80 and <= 0xa4cf or >= 0xac00 and <= 0xd7a3
            or >= 0xf900 and <= 0xfaff or >= 0xfe10 and <= 0xfe19
            or >= 0xfe30 and <= 0xfe6f or >= 0xff00 and <= 0xff60
            or >= 0xffe0 and <= 0xffe6 or >= 0x1f300 and <= 0x1faff
            or >= 0x20000 and <= 0x3fffd ? 2 : 1;
    }

    private static int DisplayWidth(string text)
    {
        int width = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) width += ElementWidth(elements.GetTextElement());
        return width;
    }

    private static void WritePadded(string text, int width)
    {
        int used = 0;
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            string element = elements.GetTextElement();
            int size = ElementWidth(element);
            if (used + size > width) break;
            Console.Write(Rune.TryGetRuneAt(element, 0, out var rune) && !Rune.IsControl(rune) ? element : " ");
            used += size;
        }
        Console.Write(new string(' ', width - used));
    }
}

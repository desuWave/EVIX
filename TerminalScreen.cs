using System.Text;

namespace EVIX;

internal sealed class TerminalScreen
{
    internal readonly record struct Cell(
        Rune Symbol,
        int Foreground,
        int Background,
        byte Attributes,
        byte Width = 1,
        string? Combining = null);

    private Cell[] cells;
    private readonly Decoder decoder =
        Encoding.UTF8.GetDecoder();

    private readonly StringBuilder parameters = new();

    public int Rows { get; private set; }
    public int Columns { get; private set; }

    public int Row { get; private set; }
    public int Column { get; private set; }

    public bool CursorVisible { get; private set; } = true;
    public bool ApplicationCursor { get; private set; }
    public bool ApplicationKeypad { get; private set; }

    private int savedRow;
    private int savedColumn;

    private int foreground = -1;
    private int background = -1;

    private byte attributes;

    private bool wrapPending;

    public bool AutoWrap { get; private set; } = true;

    private int scrollTop;
    private int scrollBottom = -1;

    private int Bottom =>
        scrollBottom < 0 ? Rows - 1 : scrollBottom;

    private Cell[]? primaryCells;

    private int primaryRow;
    private int primaryColumn;

    private int primarySavedRow;
    private int primarySavedColumn;

    private int primaryTop;
    private int primaryBottom;

    private int primaryForeground;
    private int primaryBackground;
    private byte primaryAttributes;

    private bool primaryWrapPending;

    public bool AlternateScreen =>
        primaryCells is not null;

    private int state;

    public Action<string>? Response { get; set; }

    private char pendingSurrogate;

    private Cell Blank =>
        new(new Rune(' '), foreground,
            background, attributes);

    public TerminalScreen(int rows, int columns)
    {
        if (rows < 1 || rows > 256 ||
            columns < 1 || columns > 512)
        {
            throw new ArgumentOutOfRangeException(
                "Invalid screen dimensions.");
        }

        Rows = rows;
        Columns = columns;

        cells = new Cell[rows * columns];

        Array.Fill(cells, Blank);
    }

    public static void ValidateSize(
        int rows, int columns)
    {
        if (rows < 1 || rows > 256 ||
            columns < 1 || columns > 512)
        {
            throw new ArgumentOutOfRangeException(
                "Invalid screen dimensions.");
        }
    }

    private Cell[] ResizeCells(
        Cell[] source, int rows, int columns)
    {
        Cell[] replacement = new Cell[rows * columns];

        Array.Fill(replacement, Blank);

        int copyRows = Math.Min(Rows, rows);
        int copyColumns = Math.Min(Columns, columns);

        for (int row = 0; row < copyRows; row++)
        {
            Array.Copy(
                source, row * Columns,
                replacement, row * columns,
                copyColumns);
        }

        for (int row = 0; row < rows; row++)
        {
            int start = row * columns;

            for (int column = 0;
                 column < columns; column++)
            {
                int index = start + column;

                if (replacement[index].Width == 2)
                {
                    if (column + 1 >= columns ||
                        replacement[index + 1].Width != 0)
                    {
                        replacement[index] = Blank;
                    }
                    else
                    {
                        column++;
                    }
                }
                else if (replacement[index].Width == 0)
                {
                    replacement[index] = Blank;
                }
            }
        }

        return replacement;
    }

    public void Resize(int rows, int columns)
    {
        ValidateSize(rows, columns);

        if (rows == Rows && columns == Columns)
            return;

        Cell[] replacement =
            ResizeCells(cells, rows, columns);

        Cell[]? resizedPrimary = primaryCells is null
            ? null
            : ResizeCells(primaryCells, rows, columns);

        cells = replacement;
        primaryCells = resizedPrimary;

        Rows = rows;
        Columns = columns;

        scrollTop = primaryTop = 0;
        scrollBottom = primaryBottom = -1;

        savedRow = Math.Clamp(savedRow, 0, Rows - 1);
        savedColumn = Math.Clamp(savedColumn, 0, Columns - 1);

        primaryRow = Math.Clamp(primaryRow, 0, Rows - 1);
        primaryColumn = Math.Clamp(primaryColumn, 0, Columns - 1);

        primarySavedRow = Math.Clamp(
            primarySavedRow, 0, Rows - 1);

        primarySavedColumn = Math.Clamp(
            primarySavedColumn, 0, Columns - 1);

        primaryWrapPending = false;

        Move(Row, Column);
    }

    public Cell At(int row, int column) =>
        cells[row * Columns + column];

    public string Line(int row)
    {
        StringBuilder text = new();

        for (int column = 0;
             column < Columns; column++)
        {
            Cell cell = At(row, column);

            if (cell.Width == 0)
                continue;

            text.Append(cell.Symbol.ToString());

            if (cell.Combining is not null)
                text.Append(cell.Combining);
        }

        return text.ToString();
    }

    public void Feed(ReadOnlySpan<byte> bytes)
    {
        Span<char> decoded = stackalloc char[256];

        while (!bytes.IsEmpty)
        {
            decoder.Convert(
                bytes, decoded, false,
                out int consumed,
                out int produced,
                out _);

            for (int i = 0; i < produced; i++)
                ConsumeCharacter(decoded[i]);

            bytes = bytes[consumed..];
        }
    }

    public void Feed(string text) =>
        Feed(Encoding.UTF8.GetBytes(text));

    private void ConsumeCharacter(char value)
    {
        if (pendingSurrogate != '\0')
        {
            char high = pendingSurrogate;
            pendingSurrogate = '\0';

            if (Rune.TryCreate(high, value, out Rune pair))
            {
                Consume(pair);
                return;
            }

            Consume(Rune.ReplacementChar);
        }

        if (char.IsHighSurrogate(value))
        {
            pendingSurrogate = value;
            return;
        }

        Consume(Rune.TryCreate(value, out Rune rune)
            ? rune : Rune.ReplacementChar);
    }

    private void SwitchAlternate(bool enabled)
    {
        if (enabled == AlternateScreen)
            return;

        if (enabled)
        {
            Cell[] alternate = new Cell[cells.Length];

            Array.Fill(alternate, Blank);

            primaryCells = cells;

            primaryRow = Row;
            primaryColumn = Column;

            primarySavedRow = savedRow;
            primarySavedColumn = savedColumn;

            primaryTop = scrollTop;
            primaryBottom = scrollBottom;

            primaryForeground = foreground;
            primaryBackground = background;
            primaryAttributes = attributes;

            primaryWrapPending = wrapPending;

            cells = alternate;

            scrollTop = 0;
            scrollBottom = -1;

            savedRow = savedColumn = 0;

            Move(0, 0);
        }
        else
        {
            cells = primaryCells!;

            primaryCells = null;

            scrollTop = primaryTop;
            scrollBottom = primaryBottom;

            savedRow = primarySavedRow;
            savedColumn = primarySavedColumn;

            foreground = primaryForeground;
            background = primaryBackground;
            attributes = primaryAttributes;

            Move(primaryRow, primaryColumn);

            wrapPending = primaryWrapPending &&
                AutoWrap && Column == Columns - 1;
        }
    }

    private void Move(int row, int column)
    {
        Row = Math.Clamp(row, 0, Rows - 1);
        Column = Math.Clamp(column, 0, Columns - 1);
        wrapPending = false;
    }

    private void NewLine()
    {
        wrapPending = false;

        if (Row != Bottom)
        {
            Row = Math.Min(Row + 1, Rows - 1);
            return;
        }

        ScrollRegion(1);
    }

    private void ReverseIndex()
    {
        wrapPending = false;

        if (Row != scrollTop)
        {
            Row = Math.Max(Row - 1, 0);
            return;
        }

        ScrollRegion(-1);
    }

    private void ScrollRegion(int direction)
    {
        int start = scrollTop * Columns;

        int height = Bottom - scrollTop + 1;

        int length = (height - 1) * Columns;

        if (direction > 0)
        {
            Array.Copy(
                cells, start + Columns,
                cells, start, length);

            Array.Fill(
                cells, Blank,
                Bottom * Columns,
                Columns);
        }
        else
        {
            Array.Copy(
                cells, start,
                cells, start + Columns,
                length);

            Array.Fill(
                cells, Blank,
                start, Columns);
        }
    }

    public static int DisplayWidth(Rune rune)
    {
        int value = rune.Value;

        var category = Rune.GetUnicodeCategory(rune);

        if (category ==
                System.Globalization.UnicodeCategory.NonSpacingMark ||
            category ==
                System.Globalization.UnicodeCategory.EnclosingMark ||
            category ==
                System.Globalization.UnicodeCategory.Format ||
            category ==
                System.Globalization.UnicodeCategory.Control)
        {
            return 0;
        }

        if (value is >= 0x1100 and <= 0x115f ||
            value is 0x2329 or 0x232a ||
            value is >= 0x2e80 and <= 0xa4cf &&
                value != 0x303f ||
            value is >= 0xac00 and <= 0xd7a3 ||
            value is >= 0xf900 and <= 0xfaff ||
            value is >= 0xfe10 and <= 0xfe19 ||
            value is >= 0xfe30 and <= 0xfe6f ||
            value is >= 0xff01 and <= 0xff60 ||
            value is >= 0xffe0 and <= 0xffe6 ||
            value is >= 0x1f300 and <= 0x1faff ||
            value is >= 0x20000 and <= 0x3fffd)
        {
            return 2;
        }

        return 1;
    }

    private void ClearGlyph(int row, int column)
    {
        int index = row * Columns + column;

        Cell cell = cells[index];

        if (cell.Width == 0 &&
            column > 0 &&
            cells[index - 1].Width == 2)
        {
            cells[index - 1] = Blank;
        }

        if (cell.Width == 2 &&
            column + 1 < Columns &&
            cells[index + 1].Width == 0)
        {
            cells[index + 1] = Blank;
        }

        cells[index] = Blank;
    }

    private void AppendCombining(Rune rune)
    {
        int column = wrapPending
            ? Column : Column - 1;

        if (column < 0)
            return;

        int index = Row * Columns + column;

        if (cells[index].Width == 0 &&
            column > 0)
        {
            index--;
        }

        Cell cell = cells[index];

        if (cell.Width == 0)
            return;

        string combining = cell.Combining ?? "";

        // Bound pathological combining sequences.
        if (combining.Length + rune.Utf16SequenceLength > 32)
            return;

        cells[index] = cell with
        {
            Combining = combining + rune.ToString()
        };
    }

    private void RepairRow(int row)
    {
        int start = row * Columns;

        for (int column = 0;
             column < Columns; column++)
        {
            int index = start + column;

            Cell cell = cells[index];

            if (cell.Width == 2)
            {
                if (column + 1 >= Columns ||
                    cells[index + 1].Width != 0)
                {
                    cells[index] = Blank;
                }
                else
                {
                    column++;
                }
            }
            else if (cell.Width == 0)
            {
                cells[index] = Blank;
            }
        }
    }

    private void RepairScreen()
    {
        for (int row = 0; row < Rows; row++)
            RepairRow(row);
    }

    private void Put(Rune rune)
    {
        int width = DisplayWidth(rune);

        if (width == 0)
        {
            AppendCombining(rune);
            return;
        }

        if (width == 2 && Columns == 1)
        {
            rune = Rune.ReplacementChar;
            width = 1;
        }

        if (wrapPending)
        {
            Column = 0;
            NewLine();
        }

        if (width == 2 &&
            Column == Columns - 1)
        {
            if (AutoWrap)
            {
                ClearGlyph(Row, Column);
                Column = 0;
                NewLine();
            }
            else
            {
                rune = Rune.ReplacementChar;
                width = 1;
            }
        }

        ClearGlyph(Row, Column);

        if (width == 2)
            ClearGlyph(Row, Column + 1);

        int index = Row * Columns + Column;

        cells[index] = new Cell(
            rune,
            foreground,
            background,
            attributes,
            (byte)width);

        if (width == 2)
        {
            cells[index + 1] = new Cell(
                new Rune(' '),
                foreground,
                background,
                attributes,
                0);
        }

        int next = Column + width;

        if (next >= Columns)
        {
            Column = Columns - 1;
            wrapPending = AutoWrap;
        }
        else
        {
            Column = next;
            wrapPending = false;
        }
    }

    private void Consume(Rune rune)
    {
        int value = rune.Value;

        if (state == 3)
        {
            if (value == 7)
                state = 0;
            else if (value == 27)
                state = 4;

            return;
        }

        if (state == 4)
        {
            state = value == '\\' ? 0 : 3;
            return;
        }

        if (value == 27)
        {
            state = 1;
            parameters.Clear();
            return;
        }

        if (value == 24 || value == 26)
        {
            state = 0;
            parameters.Clear();
            return;
        }

        if (state == 1)
        {
            state = 0;

            switch (value)
            {
                case '[':
                    parameters.Clear();
                    state = 2;
                    return;

                case ']':
                case 'P':
                case '^':
                case '_':
                    state = 3;
                    return;

                case '(':
                case ')':
                case '*':
                case '+':
                case '#':
                    state = 5;
                    return;

                case '7':
                    savedRow = Row;
                    savedColumn = Column;
                    return;

                case '8':
                    Move(savedRow, savedColumn);
                    return;

                case 'D':
                    NewLine();
                    return;

                case 'M':
                    ReverseIndex();
                    return;

                case 'E':
                    Column = 0;
                    NewLine();
                    return;

                case '=':
                    ApplicationKeypad = true;
                    return;

                case '>':
                    ApplicationKeypad = false;
                    return;

                case 'c':
                    Reset();
                    return;
            }

            return;
        }

        if (state == 5)
        {
            state = 0;
            return;
        }

        if (state == 6)
        {
            if (value >= 0x40 && value <= 0x7e)
                state = 0;

            return;
        }

        if (state == 2)
        {
            if (value >= 0x40 && value <= 0x7e)
            {
                state = 0;
                ExecuteCsi((char)value);

                if (value is '@' or 'P' or 'X' or 'K')
                    RepairRow(Row);

                if (value == 'J')
                    RepairScreen();
                parameters.Clear();
            }
            else if (value >= 0x20 &&
                     value <= 0x3f &&
                     parameters.Length < 128)
            {
                parameters.Append((char)value);
            }
            else
            {
                state = 6;
                parameters.Clear();
            }

            return;
        }

        switch (value)
        {
            case 13:
                Move(Row, 0);
                return;

            case 10:
            case 11:
            case 12:
                NewLine();
                return;

            case 8:
                Move(Row, Column - 1);
                return;

            case 9:
                Move(Row,
                    ((Column / 8) + 1) * 8);
                return;
        }

        if (value >= 32 &&
            value != 127 &&
            !(value >= 128 && value <= 159))
        {
            Put(rune);
        }
    }

    private void ExecuteCsi(char command)
    {
        string raw = parameters.ToString();

        bool privateMode = raw.StartsWith('?');

        if (privateMode)
            raw = raw[1..];

        string[] fields = raw.Split(';');

        int[] values = new int[fields.Length];

        for (int i = 0; i < fields.Length; i++)
        {
            if (fields[i].Length == 0)
                continue;

            if (!int.TryParse(fields[i], out int number) ||
                number < 0 ||
                number > 65535)
            {
                return;
            }

            values[i] = number;
        }

        int Value(int index, int fallback = 1)
        {
            return index < values.Length &&
                   values[index] != 0
                ? values[index] : fallback;
        }

        if (privateMode)
        {
            if (command is 'h' or 'l')
            {
                bool enabled = command == 'h';

                foreach (int mode in values)
                {
                    if (mode == 1)
                        ApplicationCursor = enabled;

                    if (mode == 7)
                    {
                        AutoWrap = enabled;

                        if (!enabled)
                            wrapPending = false;
                    }

                    if (mode == 1049)
                        SwitchAlternate(enabled);

                    if (mode == 25)
                        CursorVisible = enabled;
                }
            }

            return;
        }

        int n = Value(0);

        switch (command)
        {
            case 'A':
                Move(Row - n, Column);
                break;

            case 'B':
                Move(Row + n, Column);
                break;

            case 'C':
                Move(Row, Column + n);
                break;

            case 'D':
                Move(Row, Column - n);
                break;

            case 'E':
                Move(Row + n, 0);
                break;

            case 'F':
                Move(Row - n, 0);
                break;

            case 'G':
                Move(Row, n - 1);
                break;

            case 'd':
                Move(n - 1, Column);
                break;

            case 'H':
            case 'f':
                Move(n - 1, Value(1) - 1);
                break;

            case 'r':
            {
                int top = Value(0) - 1;
                int bottom = Value(1, Rows) - 1;

                if (top >= 0 &&
                    bottom < Rows &&
                    top < bottom)
                {
                    scrollTop = top;
                    scrollBottom = bottom;
                    Move(0, 0);
                }

                break;
            }

            case '@':
                EditCharacters(n, true);
                break;

            case 'P':
                EditCharacters(n, false);
                break;

            case 'L':
                EditLines(n, true);
                break;

            case 'M':
                EditLines(n, false);
                break;

            case 'S':
                ScrollLines(n, true);
                break;

            case 'T':
                ScrollLines(n, false);
                break;

            case 'J':
                EraseDisplay(values[0]);
                break;

            case 'K':
                EraseLine(values[0]);
                break;

            case 'X':
                Array.Fill(
                    cells, Blank,
                    Row * Columns + Column,
                    Math.Min(n, Columns - Column));
                break;

            case 'n':
                if (values[0] == 5)
                    Response?.Invoke("\u001b[0n");

                if (values[0] == 6)
                    Response?.Invoke(
                        $"\u001b[{Row + 1};{Column + 1}R");

                break;

            case 'm':
                GraphicRendition(values);
                break;

            case 's':
                savedRow = Row;
                savedColumn = Column;
                break;

            case 'u':
                Move(savedRow, savedColumn);
                break;
        }
    }

    private void EditCharacters(
        int amount, bool insert)
    {
        int start = Row * Columns + Column;

        int available = Columns - Column;

        int n = Math.Min(amount, available);

        int remaining = available - n;

        if (insert)
        {
            Array.Copy(
                cells, start,
                cells, start + n,
                remaining);

            Array.Fill(
                cells, Blank, start, n);
        }
        else
        {
            Array.Copy(
                cells, start + n,
                cells, start,
                remaining);

            Array.Fill(
                cells, Blank,
                start + remaining, n);
        }

        wrapPending = false;
    }

    private void EditLines(
        int amount, bool insert)
    {
        if (Row < scrollTop || Row > Bottom)
            return;

        int available = Bottom - Row + 1;

        int n = Math.Min(amount, available);

        int start = Row * Columns;

        int shift = n * Columns;

        int remaining =
            (available - n) * Columns;

        if (insert)
        {
            Array.Copy(
                cells, start,
                cells, start + shift,
                remaining);

            Array.Fill(
                cells, Blank, start, shift);
        }
        else
        {
            Array.Copy(
                cells, start + shift,
                cells, start,
                remaining);

            Array.Fill(
                cells, Blank,
                start + remaining, shift);
        }

        wrapPending = false;
    }

    private void ScrollLines(
        int amount, bool upward)
    {
        int n = Math.Min(
            amount, Bottom - scrollTop + 1);

        int start = scrollTop * Columns;

        int shift = n * Columns;

        int remaining =
            (Bottom - scrollTop + 1 - n) *
            Columns;

        if (upward)
        {
            Array.Copy(
                cells, start + shift,
                cells, start, remaining);

            Array.Fill(
                cells, Blank,
                start + remaining, shift);
        }
        else
        {
            Array.Copy(
                cells, start,
                cells, start + shift,
                remaining);

            Array.Fill(
                cells, Blank, start, shift);
        }
    }

    private void EraseDisplay(int mode)
    {
        int cursor = Row * Columns + Column;

        switch (mode)
        {
            case 0:
                Array.Fill(
                    cells, Blank, cursor,
                    cells.Length - cursor);
                break;

            case 1:
                Array.Fill(
                    cells, Blank, 0, cursor + 1);
                break;

            case 2:
                Array.Fill(cells, Blank);
                break;
        }
    }

    private void EraseLine(int mode)
    {
        int start = Row * Columns;

        switch (mode)
        {
            case 0:
                Array.Fill(
                    cells, Blank,
                    start + Column,
                    Columns - Column);
                break;

            case 1:
                Array.Fill(
                    cells, Blank,
                    start, Column + 1);
                break;

            case 2:
                Array.Fill(
                    cells, Blank,
                    start, Columns);
                break;
        }
    }

    private void GraphicRendition(int[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            int value = values[i];

            switch (value)
            {
                case 0:
                    foreground = background = -1;
                    attributes = 0;
                    break;

                case 1:
                    attributes |= 1;
                    break;

                case 4:
                    attributes |= 2;
                    break;

                case 7:
                    attributes |= 4;
                    break;

                case 22:
                    attributes &= 0xfe;
                    break;

                case 24:
                    attributes &= 0xfd;
                    break;

                case 27:
                    attributes &= 0xfb;
                    break;

                case 39:
                    foreground = -1;
                    break;

                case 49:
                    background = -1;
                    break;

                case 38:
                case 48:
                    if (i + 1 >= values.Length)
                        return;

                    int mode = values[++i];

                    if (mode == 5 &&
                        i + 1 < values.Length)
                    {
                        int color = values[++i];

                        if (color <= 255)
                        {
                            if (value == 38)
                                foreground = (short)color;
                            else
                                background = (short)color;
                        }
                    }
                    else if (mode == 2)
                    {
                        if (i + 3 >= values.Length)
                            return;

                        int red = values[i + 1];
                        int green = values[i + 2];
                        int blue = values[i + 3];

                        if (red <= 255 &&
                            green <= 255 &&
                            blue <= 255)
                        {
                            int color = 0x01000000 |
                                (red << 16) |
                                (green << 8) |
                                blue;

                            if (value == 38)
                                foreground = color;
                            else
                                background = color;
                        }
                        i = Math.Min(
                            i + 3, values.Length - 1);
                    }
                    else
                    {
                        return;
                    }

                    break;

                default:
                    if (value >= 30 && value <= 37)
                        foreground = (short)(value - 30);

                    if (value >= 40 && value <= 47)
                        background = (short)(value - 40);

                    if (value >= 90 && value <= 97)
                        foreground = (short)(value - 82);

                    if (value >= 100 && value <= 107)
                        background = (short)(value - 92);

                    break;
            }
        }
    }

    private void ResetExtendedState()
    {
        if (AlternateScreen)
            SwitchAlternate(false);

        AutoWrap = true;

        scrollTop = 0;
        scrollBottom = -1;

        wrapPending = false;
    }

    private void Reset()
    {
        foreground = background = -1;
        attributes = 0;
        ResetExtendedState();

        CursorVisible = true;
        ApplicationCursor = false;
        ApplicationKeypad = false;
        savedRow = savedColumn = 0;

        Move(0, 0);

        Array.Fill(cells, Blank);
    }

    public static int Render(
        string[] args, TextWriter output)
    {
        if (args.Length != 4 ||
            !int.TryParse(args[1], out int rows) ||
            !int.TryParse(args[2], out int columns))
        {
            throw new ArgumentException(
                "Usage: screen ROWS COLUMNS FILE");
        }

        TerminalScreen screen = new(rows, columns);

        using FileStream file = File.OpenRead(args[3]);

        byte[] buffer = new byte[4096];

        int count;

        while ((count = file.Read(buffer)) > 0)
            screen.Feed(buffer.AsSpan(0, count));

        for (int row = 0; row < rows; row++)
            output.WriteLine(
                screen.Line(row).TrimEnd());

        return 0;
    }

    public string EncodeKey(string name)
    {
        name = name.ToUpperInvariant();

        const string csi = "\u001b[";
        const string ss3 = "\u001bO";

        string cursor = ApplicationCursor
            ? ss3 : csi;

        if (name.StartsWith("CTRL+") &&
            name.Length == 6)
        {
            char key = name[5];

            if (key >= 'A' && key <= 'Z')
                return ((char)(key - 'A' + 1))
                    .ToString();

            if (key >= '@' && key <= '_')
                return ((char)(key & 31))
                    .ToString();

            if (key == '?')
                return "\u007f";
        }

        if (name.StartsWith("ALT+") &&
            name.Length == 5 &&
            name[4] >= 32 &&
            name[4] <= 126)
        {
            return "\u001b" +
                char.ToLowerInvariant(name[4]);
        }

        if (name.Length == 3 &&
            name.StartsWith("KP") &&
            name[2] >= '0' &&
            name[2] <= '9')
        {
            return ApplicationKeypad
                ? ss3 + (char)('p' + name[2] - '0')
                : name[2].ToString();
        }

        return name switch
        {
            "ESC" => "\u001b",
            "ENTER" => "\r",
            "TAB" => "\t",
            "SHIFT+TAB" => csi + "Z",
            "BACKSPACE" => "\u007f",
            "SPACE" => " ",

            "UP" => cursor + "A",
            "DOWN" => cursor + "B",
            "RIGHT" => cursor + "C",
            "LEFT" => cursor + "D",
            "HOME" => cursor + "H",
            "END" => cursor + "F",

            "INSERT" => csi + "2~",
            "DELETE" => csi + "3~",
            "PAGEUP" => csi + "5~",
            "PAGEDOWN" => csi + "6~",

            "F1" => ss3 + "P",
            "F2" => ss3 + "Q",
            "F3" => ss3 + "R",
            "F4" => ss3 + "S",
            "F5" => csi + "15~",
            "F6" => csi + "17~",
            "F7" => csi + "18~",
            "F8" => csi + "19~",
            "F9" => csi + "20~",
            "F10" => csi + "21~",
            "F11" => csi + "23~",
            "F12" => csi + "24~",

            "SHIFT+UP" => csi + "1;2A",
            "SHIFT+DOWN" => csi + "1;2B",
            "SHIFT+RIGHT" => csi + "1;2C",
            "SHIFT+LEFT" => csi + "1;2D",

            "ALT+UP" => csi + "1;3A",
            "ALT+DOWN" => csi + "1;3B",
            "ALT+RIGHT" => csi + "1;3C",
            "ALT+LEFT" => csi + "1;3D",

            "CTRL+UP" => csi + "1;5A",
            "CTRL+DOWN" => csi + "1;5B",
            "CTRL+RIGHT" => csi + "1;5C",
            "CTRL+LEFT" => csi + "1;5D",

            "KPENTER" => ApplicationKeypad
                ? ss3 + "M" : "\r",

            "KPDECIMAL" => ApplicationKeypad
                ? ss3 + "n" : ".",

            "KPPLUS" => ApplicationKeypad
                ? ss3 + "k" : "+",

            "KPMINUS" => ApplicationKeypad
                ? ss3 + "m" : "-",

            _ => throw new ArgumentException(
                $"Unknown terminal key: {name}")
        };
    }

    public static int Probe(TextWriter output)
    {
        void Require(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            output.WriteLine($"PASS: {name}");
        }

        TerminalScreen screen = new(3, 10);

        screen.Feed("HELLO");

        Require(
            screen.Line(0).StartsWith("HELLO"),
            "plain text");

        screen.Feed("\u001b[2;3H");
        screen.Feed("X");

        Require(
            screen.At(1, 2).Symbol.Value == 'X',
            "absolute cursor position");

        screen.Feed("\u001b[1D");
        screen.Feed("Y");

        Require(
            screen.At(1, 2).Symbol.Value == 'Y',
            "relative cursor position");

        screen.Feed("\u001b[2K");

        Require(
            screen.Line(1).Trim().Length == 0,
            "erase line");

        screen.Feed("\u001b[2J");

        Require(
            screen.Line(0).Trim().Length == 0,
            "erase display");

        Require(
            screen.Row == 1 && screen.Column == 3,
            "erase preserves cursor");

        screen.Feed("\u001b[1;1H");
        screen.Feed("\u001b[31;44;1;4mR");

        Cell colored = screen.At(0, 0);

        Require(
            colored.Foreground == 1 &&
            colored.Background == 4 &&
            colored.Attributes == 3,
            "SGR colors and attributes");

        screen.Feed("\u001b[0mN");

        Require(
            screen.At(0, 1).Foreground == -1 &&
            screen.At(0, 1).Attributes == 0,
            "SGR reset");

        screen.Feed("\u001b[38;5;202mZ");

        Require(
            screen.At(0, 2).Foreground == 202,
            "indexed color");

        screen.Feed("\u001b[?25l");

        Require(!screen.CursorVisible,
            "cursor visibility");

        screen.Feed("\u001b[?25h\u001b[?1h\u001b=");

        Require(
            screen.CursorVisible &&
            screen.ApplicationCursor &&
            screen.ApplicationKeypad,
            "terminal input modes");

        screen.Feed("\u001b[3;4H\u001b7");
        screen.Feed("\u001b[1;1H\u001b8");

        Require(
            screen.Row == 2 && screen.Column == 3,
            "cursor save and restore");

        screen.Feed("\u001bc");

        screen.Feed("\u001b[");
        screen.Feed("2;");
        screen.Feed("2H");

        Require(
            screen.Row == 1 && screen.Column == 1,
            "fragmented CSI");

        byte[] utf8 = Encoding.UTF8.GetBytes("Ева");

        foreach (byte value in utf8)
            screen.Feed(new byte[] { value });

        Require(
            screen.Line(1).Contains("Ева"),
            "fragmented UTF-8");

        screen.Feed("\u001b]0;Hidden title\u0007");

        Require(
            !screen.Line(1).Contains("Hidden"),
            "OSC isolation");

        TerminalScreen scroll = new(2, 4);

        scroll.Feed("AAAA\r\nBBBB\r\nCCCC");

        Require(
            scroll.Line(0) == "BBBB" &&
            scroll.Line(1) == "CCCC",
            "screen scrolling");

        TerminalScreen wrap = new(2, 4);

        wrap.Feed("ABCDE");

        Require(
            wrap.Line(0) == "ABCD" &&
            wrap.Line(1) == "E   ",
            "deferred line wrapping");

        TerminalScreen alternate = new(3, 10);

        alternate.Feed("\u001b[31mPRIMARY");
        alternate.Feed("\u001b[?1049h");

        Require(
            alternate.AlternateScreen &&
            alternate.Line(0).Trim().Length == 0,
            "alternate screen entry");

        alternate.Feed("\u001b[32mSECONDARY");

        alternate.Feed("\u001b[?1049h");

        Require(
            alternate.Line(0).StartsWith("SECONDARY"),
            "repeated alternate screen entry");

        alternate.Resize(4, 12);

        Require(
            alternate.Line(0).StartsWith("SECONDARY"),
            "alternate screen resize");

        alternate.Feed("\u001b[?1049l");

        Require(
            !alternate.AlternateScreen &&
            alternate.Line(0).StartsWith("PRIMARY") &&
            alternate.Rows == 4 &&
            alternate.Columns == 12 &&
            alternate.Row == 0 &&
            alternate.Column == 7,
            "primary screen restoration");

        alternate.Feed("X");

        Require(
            alternate.At(0, 7).Foreground == 1,
            "primary rendition restoration");

        alternate.Feed("\u001b[?1049h");
        alternate.Feed("TEMP");
        alternate.Feed("\u001bc");

        Require(
            !alternate.AlternateScreen &&
            alternate.Line(0).Trim().Length == 0 &&
            alternate.AutoWrap,
            "reset from alternate screen");

        TerminalScreen region = new(4, 4);

        region.Feed("TOP!\r\nAAAA\r\nBBBB\r\nEND!");

        region.Feed("\u001b[2;3r");
        region.Feed("\u001b[3;1H\n");

        Require(
            region.Line(0) == "TOP!" &&
            region.Line(1) == "BBBB" &&
            region.Line(2) == "    " &&
            region.Line(3) == "END!",
            "restricted upward scrolling");

        region.Feed("\u001b[2;1H\u001bM");

        Require(
            region.Line(0) == "TOP!" &&
            region.Line(1) == "    " &&
            region.Line(2) == "BBBB" &&
            region.Line(3) == "END!",
            "restricted reverse index");

        region.Feed("\u001b[r");
        region.Feed("\u001b[4;1H\n");

        Require(
            region.Line(0) == "    " &&
            region.Line(1) == "BBBB" &&
            region.Line(2) == "END!" &&
            region.Line(3) == "    ",
            "full scrolling region restoration");

        TerminalScreen noWrap = new(2, 4);

        noWrap.Feed("\u001b[?7lABCDE");

        Require(
            !noWrap.AutoWrap &&
            noWrap.Line(0) == "ABCE" &&
            noWrap.Line(1) == "    ",
            "disabled automatic wrapping");

        noWrap.Feed("\u001b[?7hFG");

        Require(
            noWrap.AutoWrap &&
            noWrap.Line(0) == "ABCF" &&
            noWrap.Line(1) == "G   ",
            "enabled automatic wrapping");

        output.WriteLine("EXTENDED_SCREEN_REGRESSION=PASS");
        TerminalScreen editing = new(3, 8);

        editing.Feed("ABCDEFGH");
        editing.Feed("\u001b[1;3H\u001b[2@");

        Require(
            editing.Line(0) == "AB  CDEF",
            "insert characters");

        editing.Feed("\u001b[2P");

        Require(
            editing.Line(0) == "ABCDEF  ",
            "delete characters");

        editing.Feed("\u001b[2;1H2222");
        editing.Feed("\u001b[3;1H3333");
        editing.Feed("\u001b[2;1H\u001b[L");

        Require(
            editing.Line(0) == "ABCDEF  " &&
            editing.Line(1) == "        " &&
            editing.Line(2) == "2222    ",
            "insert lines");

        editing.Feed("\u001b[M");

        Require(
            editing.Line(1) == "2222    " &&
            editing.Line(2) == "        ",
            "delete lines");

        editing.Feed("\u001b[S");

        Require(
            editing.Line(0) == "2222    ",
            "explicit scroll upward");

        editing.Feed("\u001b[T");

        Require(
            editing.Line(0) == "        " &&
            editing.Line(1) == "2222    ",
            "explicit scroll downward");

        TerminalScreen rgb = new(2, 8);

        rgb.Feed(
            "\u001b[38;2;18;52;86;" +
            "48;2;171;205;239mX");

        Cell rgbCell = rgb.At(0, 0);

        Require(
            rgbCell.Foreground == 0x01123456 &&
            rgbCell.Background == 0x01abcdef,
            "24-bit foreground and background");

        rgb.Feed("\u001b[?1049h");
        rgb.Feed("\u001b[38;2;1;2;3mY");
        rgb.Feed("\u001b[?1049lZ");

        Require(
            rgb.At(0, 1).Foreground ==
                0x01123456,
            "TrueColor rendition restoration");

        rgb.Feed("\u001b[39;49mN");

        Require(
            rgb.At(0, 2).Foreground == -1 &&
            rgb.At(0, 2).Background == -1,
            "TrueColor reset");

        TerminalScreen reports = new(6, 12);

        List<string> responses = new();

        reports.Response = responses.Add;

        reports.Feed("\u001b[5n");
        reports.Feed("\u001b[3;7H");
        reports.Feed("\u001b[");
        reports.Feed("6n");

        Require(
            responses.Count == 2 &&
            responses[0] == "\u001b[0n",
            "device status response");

        Require(
            responses[1] == "\u001b[3;7R",
            "cursor position response");

        Require(
            reports.Row == 2 &&
            reports.Column == 6,
            "response preserves cursor");

        output.WriteLine(
            "EDITING_TRUECOLOR_RESPONSES=PASS");

        TerminalScreen keyboard = new(3, 10);

        Require(
            keyboard.EncodeKey("UP") == "\u001b[A" &&
            keyboard.EncodeKey("DOWN") == "\u001b[B" &&
            keyboard.EncodeKey("RIGHT") == "\u001b[C" &&
            keyboard.EncodeKey("LEFT") == "\u001b[D",
            "normal cursor keys");

        keyboard.Feed("\u001b[?1h");

        Require(
            keyboard.EncodeKey("UP") == "\u001bOA" &&
            keyboard.EncodeKey("HOME") == "\u001bOH" &&
            keyboard.EncodeKey("END") == "\u001bOF",
            "application cursor keys");

        keyboard.Feed("\u001b[?1l");

        Require(
            keyboard.EncodeKey("UP") == "\u001b[A",
            "normal cursor mode restoration");

        Require(
            keyboard.EncodeKey("CTRL+C") == "\u0003" &&
            keyboard.EncodeKey("CTRL+D") == "\u0004" &&
            keyboard.EncodeKey("CTRL+Z") == "\u001a" &&
            keyboard.EncodeKey("CTRL+@") == "\0",
            "control key combinations");

        Require(
            keyboard.EncodeKey("ALT+A") == "\u001ba" &&
            keyboard.EncodeKey("CTRL+LEFT") ==
                "\u001b[1;5D",
            "modified keys");

        Require(
            keyboard.EncodeKey("ENTER") == "\r" &&
            keyboard.EncodeKey("TAB") == "\t" &&
            keyboard.EncodeKey("BACKSPACE") == "\u007f" &&
            keyboard.EncodeKey("ESC") == "\u001b",
            "basic keyboard controls");

        Require(
            keyboard.EncodeKey("F1") == "\u001bOP" &&
            keyboard.EncodeKey("F12") == "\u001b[24~",
            "function keys");

        Require(
            keyboard.EncodeKey("KP2") == "2",
            "numeric keypad mode");

        keyboard.Feed("\u001b=");

        Require(
            keyboard.EncodeKey("KP2") == "\u001bOr" &&
            keyboard.EncodeKey("KPENTER") == "\u001bOM",
            "application keypad mode");

        keyboard.Feed("\u001b>");

        Require(
            keyboard.EncodeKey("KP2") == "2",
            "numeric keypad restoration");

        bool rejected = false;

        try
        {
            keyboard.EncodeKey("UNKNOWN_KEY");
        }
        catch (ArgumentException)
        {
            rejected = true;
        }

        Require(rejected,
            "unknown key rejection");

        output.WriteLine("KEYBOARD_REGRESSION=PASS");
        TerminalScreen unicode = new(3, 10);

        unicode.Feed("A日本B");

        Require(
            unicode.At(0, 0).Width == 1 &&
            unicode.At(0, 1).Width == 2 &&
            unicode.At(0, 2).Width == 0 &&
            unicode.At(0, 3).Width == 2 &&
            unicode.At(0, 4).Width == 0 &&
            unicode.At(0, 5).Symbol.Value == 'B' &&
            unicode.Column == 6,
            "Japanese wide-cell placement");

        Require(
            unicode.Line(0).StartsWith("A日本B"),
            "wide-cell text reconstruction");

        TerminalScreen multilingual = new(3, 16);

        multilingual.Feed("Ева中文한글");

        Require(
            multilingual.Column == 11 &&
            multilingual.Line(0).StartsWith("Ева中文한글"),
            "Cyrillic Chinese and Korean widths");

        TerminalScreen combining = new(2, 8);

        combining.Feed("e");

        byte[] accents =
            Encoding.UTF8.GetBytes("\u0301\u0308");

        foreach (byte value in accents)
            combining.Feed(new byte[] { value });

        Require(
            combining.Column == 1 &&
            combining.At(0, 0).Combining ==
                "\u0301\u0308",
            "fragmented combining characters");

        combining.Feed("X");

        Require(
            combining.At(0, 1).Symbol.Value == 'X' &&
            combining.Line(0).StartsWith(
                "e\u0301\u0308X"),
            "combining text reconstruction");

        TerminalScreen wideWrap = new(2, 4);

        wideWrap.Feed("ABC日");

        Require(
            wideWrap.Line(0) == "ABC " &&
            wideWrap.At(1, 0).Symbol.Value == 0x65e5 &&
            wideWrap.At(1, 0).Width == 2 &&
            wideWrap.At(1, 1).Width == 0 &&
            wideWrap.Row == 1 &&
            wideWrap.Column == 2,
            "wide glyph wrapping");

        TerminalScreen overwrite = new(2, 8);

        overwrite.Feed("日本");
        overwrite.Feed("\u001b[1;2HX");

        Require(
            overwrite.At(0, 0).Symbol.Value == ' ' &&
            overwrite.At(0, 1).Symbol.Value == 'X' &&
            overwrite.At(0, 2).Width == 2 &&
            overwrite.At(0, 3).Width == 0,
            "wide glyph overwrite repair");

        TerminalScreen cropped = new(2, 4);

        cropped.Feed("A日");
        cropped.Resize(2, 2);

        Require(
            cropped.At(0, 0).Symbol.Value == 'A' &&
            cropped.At(0, 1).Symbol.Value == ' ' &&
            cropped.At(0, 1).Width == 1,
            "wide glyph clipping on resize");

        TerminalScreen erased = new(2, 8);

        erased.Feed("日本");
        erased.Feed("\u001b[1;2H\u001b[X");

        Require(
            erased.At(0, 0).Width == 1 &&
            erased.At(0, 0).Symbol.Value == ' ' &&
            erased.At(0, 1).Width == 1 &&
            erased.At(0, 2).Width == 2,
            "wide glyph repair after erase");

        TerminalScreen supplementary = new(2, 8);

        supplementary.Feed("\U0001f600X");

        Require(
            supplementary.At(0, 0).Symbol.Value == 0x1f600 &&
            supplementary.At(0, 0).Width == 2 &&
            supplementary.At(0, 1).Width == 0 &&
            supplementary.At(0, 2).Symbol.Value == 'X',
            "supplementary Unicode scalar");

        TerminalScreen unicodeAlternate = new(2, 8);

        unicodeAlternate.Feed("日本e\u0301");
        unicodeAlternate.Feed("\u001b[?1049hTEMP");
        unicodeAlternate.Resize(3, 10);
        unicodeAlternate.Feed("\u001b[?1049l");

        Require(
            unicodeAlternate.At(0, 0).Width == 2 &&
            unicodeAlternate.At(0, 1).Width == 0 &&
            unicodeAlternate.At(0, 4).Combining ==
                "\u0301",
            "Unicode alternate screen preservation");

        TerminalScreen boundedCombining = new(2, 8);

        boundedCombining.Feed("A");

        for (int i = 0; i < 128; i++)
            boundedCombining.Feed("\u0301");

        Require(
            boundedCombining.At(0, 0).Combining?.Length == 32 &&
            boundedCombining.Column == 1,
            "bounded combining storage");

        output.WriteLine("UNICODE_SCREEN_REGRESSION=PASS");
        output.WriteLine("SCREEN_REGRESSION=PASS");

        return 0;
    }
}

Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Threading.Tasks
Imports ZoppaVEditor
Imports Xunit

' 参考サイト https://rksoftware.hatenablog.com/entry/2025/04/20/160000
' dotnet test --collect:"Code Coverage"
' ReportGenerator -reports:"G:\ZoppaDSqlMapper\ZoppaDSqlTest\TestResults\c12e63a0-c1df-454f-8f4b-2fd0a3d7fa73\coverage.cobertura.xml" -targetdir:"coveragereport" -reporttypes:Html

Public Class EditorTests
    Implements IDisposable

    Private ReadOnly filePath As String =
        Path.Combine(Path.GetTempPath(), "ZVI-" & Guid.NewGuid().ToString("N") & ".txt")

    <Fact>
    Public Async Function LoadAndSavePreservesUtf8BomAndLf() As Task
        Dim content = "あ" & Char.ConvertFromUtf32(&H1F600) & vbLf
        File.WriteAllText(filePath, content, New UTF8Encoding(True))
        Dim original = File.ReadAllBytes(filePath)

        Dim editor = Await ZoppaVEditor.Editor.LoadAsync(filePath, "utf-8")
        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Equal(Of Byte)(original, File.ReadAllBytes(filePath))
    End Function

    <Fact>
    Public Sub EditCommandUsesSpecifiedEncodingForSaving()
        Dim shiftJis = Encoding.GetEncoding(932)
        File.WriteAllBytes(filePath, shiftJis.GetBytes("あ" & vbLf))
        Dim editor As New Editor(Nothing)

        RunCommand(editor, "e ++enc=shift_jis " & filePath)
        Assert.Contains("あ", editor.Render(80, 5))
        Press(editor, "i"c)
        TypeText(editor, "漢")
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Equal(Of Byte)(shiftJis.GetBytes("漢あ" & vbLf), File.ReadAllBytes(filePath))
    End Sub

    <Fact>
    Public Sub EditCommandWithoutEncodingUsesSystemDefault()
        Dim systemEncoding = Encoding.Default
        Dim content = systemEncoding.GetString(systemEncoding.GetBytes("éあ"))
        File.WriteAllBytes(filePath, systemEncoding.GetBytes(content))
        Dim editor As New Editor(Nothing, "utf-8")

        RunCommand(editor, "e " & filePath)
        Press(editor, "i"c)
        TypeText(editor, "X")
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Equal(Of Byte)(systemEncoding.GetBytes("X" & content), File.ReadAllBytes(filePath))
    End Sub

    <Fact>
    Public Sub SaveWithUnrepresentableCharacterLeavesOriginalFileIntact()
        File.WriteAllText(filePath, "abc", Encoding.ASCII)
        Dim editor As New Editor(filePath, "us-ascii")
        Press(editor, "i"c)
        TypeText(editor, "あ")
        Press(editor, ConsoleKey.Escape)

        RunCommand(editor, "wq")

        Assert.True(editor.Running)
        Assert.Equal("abc", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub SaveNormalizesMixedLineEndingsAndPreservesStandaloneCr()
        Dim original = "あ" & vbLf & vbLf & "b" & vbCr & "c" & vbCrLf
        Dim expected = "あ" & vbCrLf & vbCrLf & "b" & vbCr & "c" & vbCrLf
        File.WriteAllBytes(filePath, Encoding.UTF8.GetBytes(original))
        Dim editor As New Editor(filePath, "utf-8")

        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Equal(Of Byte)(Encoding.UTF8.GetBytes(expected), File.ReadAllBytes(filePath))
    End Sub

    <Fact>
    Public Async Function LoadReplacesInvalidUtf8AndPreservesSurroundingText() As Task
        File.WriteAllBytes(filePath, {CByte(&H41), CByte(&HFF), CByte(&H42)})

        Dim editor = Await ZoppaVEditor.Editor.LoadAsync(filePath, "utf-8")

        Assert.Contains("A�B", editor.Render(80, 5))
        RunCommand(editor, "wq")
        Assert.False(editor.Running)
        Assert.Equal(Of Byte)(Encoding.UTF8.GetBytes("A�B"), File.ReadAllBytes(filePath))
    End Function

    <Fact>
    Public Sub UndoAndRedoSplitInsertHistoryAtNewline()
        File.WriteAllText(filePath, "before", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Press(editor, "i"c)
        TypeText(editor, "あ")
        Press(editor, ConsoleKey.Enter)
        TypeText(editor, "second ")
        Press(editor, ConsoleKey.Escape)

        Assert.Contains(escape & "2;1Hsecond before", editor.Render(80, 5))
        Press(editor, "u"c)
        Dim afterFirstUndo = editor.Render(80, 5)
        Assert.Contains(escape & "1;1Hあ" & escape & "K", afterFirstUndo)
        Assert.Contains(escape & "2;1Hbefore" & escape & "K", afterFirstUndo)
        Press(editor, "u"c)
        Assert.Contains(escape & "1;1Hbefore" & escape & "K", editor.Render(80, 5))
        Assert.DoesNotContain("second", editor.Render(80, 5))

        PressRedo(editor)
        PressRedo(editor)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")
        Assert.Equal("あ" & vbCrLf & "second before", File.ReadAllText(filePath))
    End Sub

    <Theory>
    <InlineData(" ")>
    <InlineData(vbTab)>
    <InlineData("　")>
    Public Sub UndoAndRedoSplitInsertHistoryAtWhitespace(separator As String)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "i"c)
        TypeText(editor, "first" & separator & "second")
        Press(editor, ConsoleKey.Escape)

        Press(editor, "u"c)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "w")
        Assert.Equal("first" & separator, File.ReadAllText(filePath))

        PressRedo(editor)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")
        Assert.Equal("first" & separator & "second", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub RemovingWhitespaceAndJoiningLinesEndEditGroups()
        File.WriteAllText(filePath, "af b" & vbLf & "cd", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Press(editor, "j"c)
        Press(editor, "i"c)
        For index = 1 To 4
            Press(editor, ConsoleKey.Backspace)
        Next
        Press(editor, ConsoleKey.Escape)
        Assert.Contains(escape & "1;1Hacd" & escape & "K", editor.Render(80, 5))

        Press(editor, "u"c)
        Assert.Contains(escape & "1;1Hafcd" & escape & "K", editor.Render(80, 5))
        Press(editor, "u"c)
        Assert.Contains(escape & "1;1Haf bcd" & escape & "K", editor.Render(80, 5))
        Press(editor, "u"c)
        Assert.Contains(escape & "1;1Haf b" & escape & "K" & escape & "2;1Hcd", editor.Render(80, 5))
    End Sub

    <Fact>
    Public Sub UndoAndRedoTrackTheMostRecentlySavedRevision()
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "x"c)
        RunCommand(editor, "w")

        Press(editor, "u"c)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "q")
        Assert.True(editor.Running)

        PressRedo(editor)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "q")
        Assert.False(editor.Running)
        Assert.Equal("bc", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub NewEditClearsRedoHistory()
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "x"c)
        Press(editor, "u"c)
        Press(editor, ConsoleKey.Escape)
        Press(editor, "$"c)
        Press(editor, "x"c)

        PressRedo(editor)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")

        Assert.Equal("ab", File.ReadAllText(filePath))
    End Sub

    <Theory>
    <InlineData("")>
    <InlineData("prefix ")>
    Public Sub InvalidInsertInputPreservesBufferAndRedo(prefix As String)
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "x"c)
        Press(editor, "u"c)
        Press(editor, "i"c)
        Dim before = editor.Render(80, 5)

        Assert.Throws(Of EncoderFallbackException)(Sub() TypeText(editor, prefix & ChrW(&HD800)))
        Assert.Equal(before, editor.Render(80, 5))

        Press(editor, ConsoleKey.Escape)
        PressRedo(editor)
        RunCommand(editor, "wq")
        Assert.Equal("bc", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub RedoRequiresCtrlRInNormalMode()
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Press(editor, "x"c)
        Press(editor, "u"c)
        Press(editor, "r"c)
        Assert.Contains(escape & "1;1Habc", editor.Render(80, 5))

        RunCommand(editor, "r")
        Dim rendered = editor.Render(80, 5)
        Assert.Contains(escape & "1;1Habc", rendered)
        Assert.Contains("r" & escape & "K", rendered)

        PressRedo(editor)
        Assert.Contains(escape & "1;1Hbc", editor.Render(80, 5))
    End Sub

    Private Shared Sub PressRedo(editor As Editor)
        editor.HandleKey(New ConsoleKeyInfo(ChrW(&H12), ConsoleKey.R, False, False, True))
    End Sub

    <Theory>
    <InlineData(False)>
    <InlineData(True)>
    Public Sub OpenLineSupportsUndoAndRedo(atLastLine As Boolean)
        File.WriteAllText(filePath, "first" & vbLf & "last", New UTF8Encoding(False))
        Dim editor As New Editor(filePath, "utf-8")
        If atLastLine Then Press(editor, "j"c)
        Press(editor, "l"c)
        Press(editor, "o"c)
        TypeText(editor, "new")
        Press(editor, ConsoleKey.Escape)
        Press(editor, "u"c)
        Press(editor, "u"c)
        RunCommand(editor, "w")
        Assert.Equal("first" & vbLf & "last", File.ReadAllText(filePath))

        PressRedo(editor)
        PressRedo(editor)
        RunCommand(editor, "wq")
        Dim expected = If(atLastLine, "first" & vbLf & "last" & vbLf & "new", "first" & vbLf & "new" & vbLf & "last")
        Assert.Equal(expected, File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub ShiftIInsertsBeforeLeadingWhitespace()
        File.WriteAllText(filePath, "first" & vbLf & "  text", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "j"c)
        Press(editor, "$"c)
        editor.HandleKey(New ConsoleKeyInfo("I"c, ConsoleKey.I, True, False, False))
        TypeText(editor, "X")
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Equal("first" & vbLf & "X  text", File.ReadAllText(filePath))
    End Sub

    <Theory>
    <InlineData(False)>
    <InlineData(True)>
    Public Sub PasteInsertsOnTheRequestedSideOfTheCursor(beforeCursor As Boolean)
        Dim emoji = Char.ConvertFromUtf32(&H1F600)
        File.WriteAllText(filePath, "a" & emoji & "z", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8", Nothing, Function() "漢")
        Press(editor, "l"c)
        editor.HandleKey(New ConsoleKeyInfo(If(beforeCursor, "P"c, "p"c), ConsoleKey.P, beforeCursor, False, False))
        RunCommand(editor, "wq")

        Assert.Equal(If(beforeCursor, "a漢" & emoji & "z", "a" & emoji & "漢z"), File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub MultilinePasteKeepsTheOriginalSuffixAndIsOneUndoStep()
        File.WriteAllText(filePath, "ab", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8", Nothing, Function() "x" & vbCrLf & "y" & vbLf & "z" & vbCr)
        Dim escape = ChrW(27) & "["
        Press(editor, "p"c)
        Assert.Contains(escape & "4;1Hb" & escape & "K", editor.Render(80, 6))
        Press(editor, "u"c)
        Assert.Contains(escape & "1;1Hab" & escape & "K", editor.Render(80, 6))

        PressRedo(editor)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")
        Assert.Equal(String.Join(vbCrLf, {"ax", "y", "z", "b"}), File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub EmptyClipboardDoesNotModifyTheFile()
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8", Nothing, Function() String.Empty)
        Press(editor, "p"c)

        RunCommand(editor, "q")
        Assert.False(editor.Running)
        Assert.Equal("abc", File.ReadAllText(filePath))
    End Sub

    <Theory>
    <InlineData("y"c)>
    <InlineData("c"c)>
    Public Sub RepeatedCopyKeyCopiesTheCurrentLineWithALineBreak(copyKey As Char)
        File.WriteAllText(filePath, "first" & vbLf & "最後", Encoding.UTF8)
        Dim copied As String = Nothing
        Dim editor As New Editor(filePath, "utf-8", Sub(text) copied = text)
        Press(editor, "j"c)
        Press(editor, copyKey)
        Assert.Null(copied)

        Press(editor, copyKey)
        Assert.Equal("最後" & vbCrLf, copied)
        RunCommand(editor, "q")
        Assert.False(editor.Running)
    End Sub

    <Theory>
    <InlineData("y"c)>
    <InlineData("c"c)>
    Public Sub CopyKeyCopiesOnlyTheSelectedCharactersAndLineBreaks(copyKey As Char)
        File.WriteAllText(filePath, "ab" & vbLf & vbLf & "cd", Encoding.UTF8)
        Dim copied As String = Nothing
        Dim editor As New Editor(filePath, "utf-8", Sub(text) copied = text)
        Press(editor, "l"c)
        Press(editor, "v"c)
        Press(editor, "j"c)
        Press(editor, "j"c)

        Press(editor, copyKey)
        Assert.Equal("b" & vbCrLf & vbCrLf & "c", copied)
        Assert.DoesNotContain(ChrW(27) & "[7m", editor.Render(80, 5))
    End Sub

    <Theory>
    <InlineData("y"c)>
    <InlineData("c"c)>
    Public Sub CopyKeyCopiesAllSelectedLinesIncludingEmptyLines(copyKey As Char)
        File.WriteAllText(filePath, "first" & vbLf & vbLf & "last", Encoding.UTF8)
        Dim copied As String = Nothing
        Dim editor As New Editor(filePath, "utf-8", Sub(text) copied = text)
        Press(editor, "j"c)
        Press(editor, "V"c)
        Press(editor, "k"c)

        Press(editor, copyKey)
        Assert.Equal("first" & vbCrLf & vbCrLf, copied)
    End Sub

    <Fact>
    Public Sub ClipboardFailureKeepsTheSelectionActive()
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8",
                                 Sub(text)
                                     Throw New System.Runtime.InteropServices.ExternalException()
                                 End Sub)
        Press(editor, "v"c)
        Press(editor, "y"c)
        Assert.Contains(ChrW(27) & "[7ma", editor.Render(80, 5))
    End Sub

    <Fact>
    Public Sub VSelectsUnicodeCharactersAndSpacesInBothDirections()
        Dim emoji = Char.ConvertFromUtf32(&H1F600)
        File.WriteAllText(filePath, "a" & emoji & " b", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Dim reversed = escape & "7m"
        Dim reset = escape & "27m"
        Press(editor, "l"c)
        Press(editor, "v"c)
        Assert.Contains("a" & reversed & emoji & reset & " b", editor.Render(80, 5))

        Press(editor, ConsoleKey.RightArrow)
        Assert.Contains("a" & reversed & emoji & " " & reset & "b", editor.Render(80, 5))
        Press(editor, "h"c)
        Press(editor, "h"c)
        Assert.Contains(reversed & "a" & emoji & reset & " b", editor.Render(80, 5))

        Press(editor, "v"c)
        Assert.DoesNotContain(reversed, editor.Render(80, 5))
    End Sub

    <Fact>
    Public Sub CharacterSelectionIncludesEmptyLinesAndLineBreaks()
        File.WriteAllText(filePath, "ab" & vbLf & vbLf & "cd", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Dim reversed = escape & "7m"
        Dim reset = escape & "27m"
        Press(editor, "l"c)
        Press(editor, "v"c)
        Press(editor, "j"c)
        Press(editor, ConsoleKey.DownArrow)

        Dim rendered = editor.Render(80, 5)
        Assert.Contains(escape & "1;1Ha" & reversed & "b " & reset, rendered)
        Assert.Contains(escape & "2;1H" & reversed & " " & reset, rendered)
        Assert.Contains(escape & "3;1H" & reversed & "c" & reset & "d", rendered)

        Press(editor, "k"c)
        Assert.Contains(escape & "2;1H" & reversed & " " & reset, editor.Render(80, 5))
        Press(editor, ConsoleKey.Escape)
        Assert.DoesNotContain(reversed, editor.Render(80, 5))
        RunCommand(editor, "q")
        Assert.False(editor.Running)
    End Sub

    <Fact>
    Public Sub ShiftVExtendsLineSelectionInBothDirections()
        File.WriteAllText(filePath, "first" & vbLf & "middle" & vbLf & "last", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Dim reversed = escape & "7m"
        Press(editor, "j"c)
        editor.HandleKey(New ConsoleKeyInfo("V"c, ConsoleKey.V, True, False, False))

        Dim selected = editor.Render(40, 5)
        Assert.Contains(escape & "1;1Hfirst", selected)
        Assert.Contains(escape & "2;1H" & reversed & "middle", selected)
        Assert.Contains(escape & "3;1Hlast", selected)

        Press(editor, "k"c)
        selected = editor.Render(40, 5)
        Assert.Contains(escape & "1;1H" & reversed & "first", selected)
        Assert.Contains(escape & "2;1H" & reversed & "middle", selected)

        Press(editor, ConsoleKey.DownArrow)
        Press(editor, ConsoleKey.DownArrow)
        selected = editor.Render(40, 5)
        Assert.Contains(escape & "1;1Hfirst", selected)
        Assert.Contains(escape & "2;1H" & reversed & "middle", selected)
        Assert.Contains(escape & "3;1H" & reversed & "last", selected)

        Press(editor, ConsoleKey.Escape)
        Assert.DoesNotContain(reversed, editor.Render(40, 5))
        RunCommand(editor, "q")
        Assert.False(editor.Running)
    End Sub

    <Fact>
    Public Sub LineSelectionHighlightsAnEmptyLineWithoutHighlightingTheGutter()
        File.WriteAllText(filePath, "first" & vbLf & vbLf & "last", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        RunCommand(editor, "set number")
        Press(editor, "j"c)
        Press(editor, "V"c)

        Dim selected = editor.Render(20, 5)
        Assert.Contains(escape & "2;1H" & escape & "33m2" & escape & "39m " &
                        escape & "7m" & New String(" "c, 17) & escape & "27m" & escape & "K", selected)
        Press(editor, "V"c)
        Assert.DoesNotContain(escape & "7m", editor.Render(20, 5))
    End Sub

    <Fact>
    Public Sub DoubleDDeletesOneLineAndSupportsUndoAndRedo()
        File.WriteAllText(filePath, "first" & vbLf & "削除" & vbLf & "last" & vbLf, Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Press(editor, "j"c)
        Press(editor, "$"c)
        Press(editor, "d"c)
        Assert.Contains("削除", editor.Render(80, 5))
        Press(editor, "d"c)
        Assert.DoesNotContain("削除", editor.Render(80, 5))
        Assert.EndsWith(escape & "2;1H" & escape & "?25h", editor.Render(80, 5))

        Press(editor, "u"c)
        Assert.Contains("削除", editor.Render(80, 5))
        PressRedo(editor)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")
        Assert.Equal("first" & vbLf & "last" & vbLf, File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub DoubleDCanClearTheOnlyLineAfterAPendingDeleteIsCancelled()
        File.WriteAllText(filePath, "only", New UTF8Encoding(False))
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "d"c)
        Press(editor, ConsoleKey.Escape)
        Press(editor, "d"c)
        Assert.Contains(ChrW(27) & "[1;1Honly", editor.Render(80, 5))

        Press(editor, "d"c)
        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Empty(File.ReadAllBytes(filePath))
    End Sub

    <Theory>
    <InlineData(True)>
    <InlineData(False)>
    Public Sub InsertDeleteKeysRemoveWholeCharactersAndJoinLines(backward As Boolean)
        Dim emoji = Char.ConvertFromUtf32(&H1F600)
        File.WriteAllText(filePath, "a" & emoji & vbLf & "b", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, If(backward, "j"c, "l"c))
        Press(editor, "i"c)

        Dim key = If(backward, ConsoleKey.Backspace, ConsoleKey.Delete)
        Press(editor, key)
        Press(editor, key)
        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "wq")

        Assert.Equal("ab", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub InsertDeleteKeysAtFileBoundariesLeaveBufferClean()
        File.WriteAllText(filePath, "a", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "i"c)
        Press(editor, ConsoleKey.Backspace)
        Press(editor, ConsoleKey.RightArrow)
        Press(editor, ConsoleKey.Delete)
        Press(editor, ConsoleKey.Escape)

        RunCommand(editor, "q")
        Assert.False(editor.Running)
        Assert.Equal("a", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub InsertSplitAndDeleteUnicodeCharacter()
        Dim editor As New Editor(filePath, "utf-8")
        Press(editor, "i"c)
        TypeText(editor, "あ")
        TypeText(editor, Char.ConvertFromUtf32(&H1F600))
        Press(editor, ConsoleKey.Enter)
        TypeText(editor, "b")
        Press(editor, ConsoleKey.Escape)
        Press(editor, ConsoleKey.UpArrow)
        Press(editor, "$"c)
        Press(editor, "x"c)
        RunCommand(editor, "wq")

        Assert.False(editor.Running)
        Assert.Equal("あ" & vbCrLf & "b", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub QuitProtectsUnsavedChangesAndForcedQuitPreservesFile()
        File.WriteAllText(filePath, "abc")
        Dim editor As New Editor(filePath)
        Press(editor, "x"c)

        RunCommand(editor, "q")
        Assert.True(editor.Running)
        RunCommand(editor, "q!")

        Assert.False(editor.Running)
        Assert.Equal("abc", File.ReadAllText(filePath))
    End Sub

    <Fact>
    Public Sub AdminWithUnsavedChangesKeepsEditorOpen()
        Dim originalCulture = CultureInfo.CurrentUICulture
        Try
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US")
            Dim editor As New Editor(filePath)
            Press(editor, "i"c)
            TypeText(editor, "draft")
            Press(editor, ConsoleKey.Escape)

            RunCommand(editor, "admin")

            Assert.True(editor.Running)
            Assert.Contains("Save changes with :w", editor.Render(80, 6))
            RunCommand(editor, "wq")
            Assert.Equal("draft", File.ReadAllText(filePath))
        Finally
            CultureInfo.CurrentUICulture = originalCulture
        End Try
    End Sub

    <Fact>
    Public Sub SearchFindsNextMatchAndWrapsToFileStart()
        Dim content = "検索語 a.b" & vbLf & Char.ConvertFromUtf32(&H1F600) & "検索語 aXb"
        File.WriteAllText(filePath, content, Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["

        RunSearch(editor, "検索語")
        Assert.EndsWith(escape & "2;3H" & escape & "?25h", editor.Render(80, 5))
        RunSearch(editor, "検索語")
        Dim wrapped = editor.Render(80, 5)
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", wrapped)
        Assert.Contains(SearchHatch("検索語", cursorIndex:=0), wrapped)
        RunSearch(editor, "a.b")
        Assert.EndsWith(escape & "1;8H" & escape & "?25h", editor.Render(80, 5))

        RunCommand(editor, "q")
        Assert.False(editor.Running)
    End Sub

    <Fact>
    Public Sub RepeatSearchMovesBothWaysAndHighlightsEveryMatch()
        File.WriteAllText(filePath, "hit hit" & vbLf & "hit", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Dim highlighted = SearchHatch("hit")

        RunSearch(editor, "hit")
        Dim rendered = editor.Render(80, 5)
        Assert.Contains(highlighted & " " & SearchHatch("hit", cursorIndex:=0), rendered)
        Assert.Contains(escape & "2;1H" & highlighted & escape & "K" & escape & "3;1H", rendered)
        Assert.EndsWith(escape & "1;5H" & escape & "?25h", rendered)

        Press(editor, "l"c)
        Assert.Contains(highlighted & " " & SearchHatch("hit", cursorIndex:=1), editor.Render(80, 5))
        Press(editor, "n"c)
        Assert.EndsWith(escape & "2;1H" & escape & "?25h", editor.Render(80, 5))
        Press(editor, "n"c)
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", editor.Render(80, 5))
        editor.HandleKey(New ConsoleKeyInfo("N"c, ConsoleKey.N, True, False, False))
        Assert.EndsWith(escape & "2;1H" & escape & "?25h", editor.Render(80, 5))
        Press(editor, "N"c)
        Assert.EndsWith(escape & "1;5H" & escape & "?25h", editor.Render(80, 5))
    End Sub

    <Fact>
    Public Sub SearchHighlightsUpdateWhenTheBufferChanges()
        File.WriteAllText(filePath, "hit hit", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["

        RunSearch(editor, "hit")
        Press(editor, "x"c)
        Assert.Contains(SearchHatch("hit") & " it", editor.Render(80, 5))

        Press(editor, "n"c)
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", editor.Render(80, 5))
    End Sub

    Private Shared Function SearchHatch(text As String, Optional cursorIndex As Integer = -1) As String
        Dim escape = ChrW(27) & "["
        Dim highlightColor = escape & "30;48;2;216;247;220m"
        Dim cursorColor = escape & "97;48;2;22;101;52m"
        Dim reset = escape & "39;49m"
        If cursorIndex < 0 Then Return highlightColor & text & reset
        Dim before = If(cursorIndex > 0, highlightColor & text.Substring(0, cursorIndex), "")
        Dim after = If(cursorIndex < text.Length - 1, highlightColor & text.Substring(cursorIndex + 1), "")
        Return before & cursorColor & text(cursorIndex) & after & reset
    End Function

    <Fact>
    Public Sub MissingOrCancelledSearchKeepsCursorInPlace()
        File.WriteAllText(filePath, "alpha beta", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["

        Press(editor, "/"c)
        TypeText(editor, "beta")
        Assert.Contains("/beta", editor.Render(80, 5))
        Press(editor, ConsoleKey.Escape)
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", editor.Render(80, 5))

        RunSearch(editor, "ALPHA")
        Dim rendered = editor.Render(80, 5)
        Assert.Contains("ALPHA", rendered)
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", rendered)
    End Sub

    <Theory>
    <InlineData(":")>
    <InlineData("/")>
    Public Sub InvalidPromptInputDoesNotPreventBackspace(prompt As String)
        Dim editor As New Editor(filePath, "utf-8")
        Dim emoji = Char.ConvertFromUtf32(&H1F600)
        Press(editor, prompt(0))
        TypeText(editor, "a" & emoji)
        Dim before = editor.Render(80, 5)
        Assert.Contains(prompt & "a" & emoji, before)

        TypeText(editor, "x" & ChrW(&HD800))
        Assert.Equal(before, editor.Render(80, 5))

        Press(editor, ConsoleKey.Backspace)
        Assert.Contains(prompt & "a" & ChrW(27) & "[K", editor.Render(80, 5))
    End Sub

    Private Shared Sub RunSearch(editor As Editor, term As String)
        Press(editor, "/"c)
        TypeText(editor, term)
        Press(editor, ConsoleKey.Enter)
    End Sub

    <Fact>
    Public Sub NumericCommandMovesToTheRequestedLineStart()
        File.WriteAllText(filePath, "first" & vbLf & "second" & vbLf & "third", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Press(editor, "$"c)

        RunCommand(editor, "3")
        Dim rendered = editor.Render(80, 3)
        Assert.Contains(escape & "2;1Hthird", rendered)
        Assert.EndsWith(escape & "2;1H" & escape & "?25h", rendered)

        RunCommand(editor, "1")
        rendered = editor.Render(80, 3)
        Assert.Contains(escape & "1;1Hfirst", rendered)
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", rendered)
    End Sub

    <Theory>
    <InlineData(False, 3, 2)>
    <InlineData(True, 4, 1)>
    Public Sub FileBoundaryCommandsMoveToStartAndEnd(trailingNewline As Boolean, lastRow As Integer, lastColumn As Integer)
        Dim content = "first" & vbLf & "middle" & vbLf & "a" & Char.ConvertFromUtf32(&H1F600)
        File.WriteAllText(filePath, content & If(trailingNewline, vbLf, ""), Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Press(editor, "j"c)

        RunCommand(editor, "$")
        Assert.EndsWith(escape & lastRow & ";" & lastColumn & "H" & escape & "?25h", editor.Render(80, 6))

        RunCommand(editor, "0")
        Assert.EndsWith(escape & "1;1H" & escape & "?25h", editor.Render(80, 6))
    End Sub

    <Theory>
    <InlineData("4")>
    <InlineData("99999999999999999999")>
    Public Sub OutOfRangeNumericCommandKeepsTheCursorInPlace(command As String)
        File.WriteAllText(filePath, "first" & vbLf & "second" & vbLf & "third", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim originalCulture = CultureInfo.CurrentUICulture
        Try
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US")
            Press(editor, "l"c)
            RunCommand(editor, command)

            Dim rendered = editor.Render(80, 5)
            Assert.Contains("Enter a line number from 1 to 3.", rendered)
            Assert.EndsWith(ChrW(27) & "[1;2H" & ChrW(27) & "[?25h", rendered)
        Finally
            CultureInfo.CurrentUICulture = originalCulture
        End Try
    End Sub

    <Fact>
    Public Sub OnlyRowsPastEndOfFileUseBlueTilde()
        File.WriteAllText(filePath, "~" & vbLf)
        Dim editor As New Editor(filePath)
        RunCommand(editor, "set number")
        Dim escape = ChrW(27) & "["
        Dim rendered = editor.Render(80, 4)

        Assert.Contains(escape & "33m1" & escape & "39m ~", rendered)
        Assert.Contains(escape & "33m2" & escape & "39m " & escape & "K" & escape & "3;1H", rendered)
        Assert.Contains(escape & "3;1H" & escape & "34m~" & escape & "39m" & escape & "K", rendered)
    End Sub

    <Theory>
    <InlineData("en-US", "Ln 2/3, Col 3", "INSERT")>
    <InlineData("ja-JP", "2/3 行 3 列", "挿入")>
    Public Sub NormalStatusShowsCursorPositionAndTotalLines(culture As String, position As String, insertLabel As String)
        File.WriteAllText(filePath, "a" & vbLf & "あB" & vbLf & "c", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim originalCulture = CultureInfo.CurrentUICulture
        Dim statusStart = ChrW(27) & "[4;1H"
        Try
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture)
            RunCommand(editor, "set number")
            Press(editor, ConsoleKey.DownArrow)
            Press(editor, ConsoleKey.RightArrow)
            Assert.Contains(statusStart & position & "  ", editor.Render(80, 4))

            Press(editor, "i"c)
            Assert.Contains(statusStart & insertLabel & "  ", editor.Render(80, 4))
        Finally
            CultureInfo.CurrentUICulture = originalCulture
        End Try
    End Sub

    <Fact>
    Public Sub RenderWritesTextBeforeErasingTheRestOfEachRow()
        File.WriteAllText(filePath, "abc", Encoding.UTF8)
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["

        Press(editor, "x"c)
        Press(editor, ":"c)
        Dim rendered = editor.Render(80, 3)
        Assert.Contains(escape & "1;1Hbc" & escape & "K", rendered)
        Assert.Contains(escape & "3;1H:" & escape & "K", rendered)
        Assert.DoesNotContain(escape & "2K", rendered)

        Press(editor, ConsoleKey.Escape)
        RunCommand(editor, "help")
        Dim help = editor.Render(80, 3)
        Assert.Contains(escape & "K" & escape & "2;1H", help)
        Assert.EndsWith(escape & "K", help)
        Assert.DoesNotContain(escape & "2K", help)
    End Sub

    <Theory>
    <InlineData("set number", "set nonumber")>
    <InlineData("set nu", "set nonu")>
    Public Sub LineNumbersToggleAndFollowVerticalScroll(enable As String, disable As String)
        File.WriteAllText(filePath, String.Join(vbLf, Enumerable.Repeat("あB", 10)))
        Dim editor As New Editor(filePath, "utf-8")
        Dim escape = ChrW(27) & "["
        Dim yellow = escape & "33m"
        Dim reset = escape & "39m"
        Assert.DoesNotContain(yellow, editor.Render(80, 3))

        RunCommand(editor, enable)
        Dim numbered = editor.Render(80, 3)
        Assert.Contains(yellow & " 1" & reset & " あB", numbered)
        Assert.Contains(escape & "1;4H" & escape & "?25h", numbered)
        Assert.DoesNotContain(yellow, editor.Render(4, 3))

        For index = 1 To 9
            Press(editor, ConsoleKey.DownArrow)
        Next
        Press(editor, ConsoleKey.RightArrow)
        Dim scrolled = editor.Render(80, 3)
        Assert.Contains(yellow & "10" & reset & " あB", scrolled)
        Assert.Contains(escape & "2;6H" & escape & "?25h", scrolled)

        RunCommand(editor, disable)
        Assert.DoesNotContain(yellow, editor.Render(80, 3))
        RunCommand(editor, "q")
        Assert.False(editor.Running)
    End Sub

    <Theory>
    <InlineData("en-US", "ZV keyboard reference")>
    <InlineData("ja-JP", "ZV キー操作一覧")>
    <InlineData("fr-FR", "ZV keyboard reference")>
    Public Sub HelpUsesUiCultureAndReturnsToEditBuffer(culture As String, title As String)
        Dim originalCulture = CultureInfo.CurrentUICulture
        Try
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture)
            Dim editor As New Editor(filePath)
            Press(editor, "i"c)
            TypeText(editor, "draft")
            Press(editor, ConsoleKey.Escape)
            RunCommand(editor, "help")

            Assert.Contains(title, editor.Render(80, 5))
            Press(editor, ConsoleKey.DownArrow)
            Assert.DoesNotContain(title, editor.Render(80, 5))

            Press(editor, ConsoleKey.Escape)
            RunCommand(editor, "wq")
            Assert.Equal("draft", File.ReadAllText(filePath))
        Finally
            CultureInfo.CurrentUICulture = originalCulture
        End Try
    End Sub

    Private Shared Sub RunCommand(editor As Editor, command As String)
        Press(editor, ":"c)
        For Each character In command
            TypeText(editor, character.ToString())
        Next
        Press(editor, ConsoleKey.Enter)
    End Sub

    Private Shared Sub Press(editor As Editor, character As Char)
        editor.HandleKey(New ConsoleKeyInfo(character, ConsoleKey.NoName, False, False, False))
    End Sub

    Private Shared Sub Press(editor As Editor, key As ConsoleKey)
        editor.HandleKey(New ConsoleKeyInfo(ChrW(0), key, False, False, False))
    End Sub

    Private Shared Sub TypeText(editor As Editor, text As String)
        editor.HandleKey(New ConsoleKeyInfo(text(0), ConsoleKey.NoName, False, False, False), text)
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        File.Delete(filePath)
    End Sub
End Class

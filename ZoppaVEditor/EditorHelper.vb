Option Strict On
Option Explicit On

Imports System.ComponentModel
Imports System.IO
Imports System.Security.Principal
Imports System.Text

''' <summary>
''' ヘルパーモジュールです。
''' </summary>
Module EditorHelper

    ''' <summary>
    ''' 改行コードのバイト配列です（CRLF）。
    ''' </summary>
    Public ReadOnly crlfBytes As Byte() = {13, 10}

    ''' <summary>
    ''' 改行コードのバイト配列です（LF）。
    ''' </summary>
    Public ReadOnly lfBytes As Byte() = {10}

    ''' <summary>
    ''' デコードできない文字を置換するための文字列です。
    ''' </summary>
    Public Const DecodeReplacement As String = "�"

    ''' <summary>
    ''' 現在のプロセスを管理者権限で再起動します。
    ''' </summary>
    ''' <param name="filePath">再起動後に開く対象ファイルパス。</param>
    ''' <returns>成功時はNothing、失敗時は表示用メッセージ。</returns>
    Friend Function RestartAsAdministrator(filePath As String, codePage As Integer) As String
        Const errorCancelled As Integer = 1223

        Try
            ' 管理者権限で実行中かどうかを確認、実行中であれば再起動不要
            Using identity = WindowsIdentity.GetCurrent()
                Dim principal As New WindowsPrincipal(identity)
                If principal.IsInRole(WindowsBuiltInRole.Administrator) Then
                    Return GetText(TextKey.AdminAlreadyElevated)
                End If
            End Using

            ' 管理者権限で再起動するためのプロセスを開始
            Dim startInfo As New ProcessStartInfo With {
                .FileName = GetType(Program).Assembly.Location,
                .WorkingDirectory = Environment.CurrentDirectory,
                .UseShellExecute = True,
                .Verb = "runas",
                .Arguments = "--encoding " & codePage.ToString(Globalization.CultureInfo.InvariantCulture)
            }

            ' 引数が指定されている場合は、再起動後に開く対象ファイルパスを引数として渡す
            If filePath IsNot Nothing Then
                Dim fullPath = Path.GetFullPath(filePath)
                Dim trailingSlashes = fullPath.Length - fullPath.TrimEnd("\"c).Length
                startInfo.Arguments &= " """ & fullPath & New String("\"c, trailingSlashes) & """"
            End If
            Using elevated = Process.Start(startInfo)
                If elevated Is Nothing Then Return GetText(TextKey.AdminRestartFailed)
            End Using
            Return Nothing

        Catch ex As Win32Exception When ex.NativeErrorCode = errorCancelled
            Return GetText(TextKey.AdminRestartCancelled)

        Catch ex As Exception When TypeOf ex Is Win32Exception OrElse
                                   TypeOf ex Is IOException OrElse
                                   TypeOf ex Is ArgumentException OrElse
                                   TypeOf ex Is InvalidOperationException OrElse
                                   TypeOf ex Is UnauthorizedAccessException OrElse
                                   TypeOf ex Is System.Security.SecurityException
            Return GetText(TextKey.AdminRestartFailed) & " " & ex.Message
        End Try
    End Function

    ''' <summary>
    ''' 指定した開始位置と長さでバイト配列を切り出します。
    ''' </summary>
    ''' <param name="bytes">切り出し元のバイト配列。</param>
    ''' <param name="start">切り出し開始位置。</param>
    ''' <param name="length">切り出すバイト数。</param>
    ''' <returns>切り出したバイト配列。</returns>
    Friend Function Slice(bytes As Byte(), start As Integer, length As Integer) As Byte()
        If length = 0 Then
            ' 長さが0の場合は空の配列を返す
            Return Array.Empty(Of Byte)()
        Else
            ' 長さが0より大きい場合は指定した範囲のバイト配列を返す
            Dim result(length - 1) As Byte
            Buffer.BlockCopy(bytes, start, result, 0, length)
            Return result
        End If
    End Function

    ''' <summary>
    ''' 指定範囲のバイト列を別のバイト列で置換します。
    ''' </summary>
    ''' <param name="line">置換対象のバイト配列。</param>
    ''' <param name="start">置換開始位置。</param>
    ''' <param name="ending">置換終了位置（この位置以降は保持）。</param>
    ''' <param name="replacement">置換後に挿入するバイト配列。</param>
    ''' <returns>置換結果のバイト配列。</returns>
    Friend Function ReplaceBytes(line As Byte(), start As Integer, ending As Integer, replacement As Byte()) As Byte()
        Dim result(start + replacement.Length + line.Length - ending - 1) As Byte
        Buffer.BlockCopy(line, 0, result, 0, start)
        Buffer.BlockCopy(replacement, 0, result, start, replacement.Length)
        Buffer.BlockCopy(line, ending, result, start + replacement.Length, line.Length - ending)
        Return result
    End Function

    ''' <summary>
    ''' 指定したパスのファイルをバイト配列として読み込みます。
    ''' </summary>
    ''' <param name="path">読み込むファイルのパス。</param>
    ''' <returns>読み込んだバイト配列。ファイルが存在しない場合は空配列。</returns>
    Friend Function ReadFile(path As String) As Byte()
        Try
            Return File.ReadAllBytes(path)
        Catch ex As FileNotFoundException
            Return Array.Empty(Of Byte)()
        End Try
    End Function

    ''' <summary>
    ''' UTF-8の継続バイトを考慮して1文字前の列位置を返します。
    ''' </summary>
    ''' <param name="line">対象のバイト配列。</param>
    ''' <param name="index">現在の列位置。</param>
    ''' <returns>1文字前の列位置。</returns>
    Friend Function PreviousColumn(line As Byte(), index As Integer) As Integer
        If index = 0 Then
            ' 1文字前が存在しない場合は0を返す
            Return 0
        Else
            ' UTF-8の継続バイトは0x80～0xBFの範囲にあるため、先頭バイトが0xC0以上であれば1文字前の位置を返す
            index -= 1
            While (line(index) And &HC0) = &H80
                index -= 1
            End While
            Return index
        End If
    End Function

    ''' <summary>
    ''' UTF-8の継続バイトを考慮して1文字後の列位置を返します。
    ''' </summary>
    ''' <param name="line">対象のバイト配列。</param>
    ''' <param name="index">現在の列位置。</param>
    ''' <returns>1文字後の列位置。</returns>
    Friend Function NextColumn(line As Byte(), index As Integer) As Integer
        If index = line.Length Then
            ' 1文字後が存在しない場合は現在の位置を返す
            Return index
        Else
            ' UTF-8の継続バイトは0x80～0xBFの範囲にあるため、先頭バイトが0xC0以上であれば1文字後の位置を返す
            index += 1
            While index < line.Length AndAlso (line(index) And &HC0) = &H80
                index += 1
            End While
            Return index
        End If
    End Function

    ''' <summary>
    ''' UTF-8バイト列上の指定位置が空白文字かどうかを判定します。
    ''' </summary>
    ''' <param name="line">対象のバイト配列。</param>
    ''' <param name="index">判定する位置。</param>
    ''' <returns>空白文字の場合はTrue、それ以外はFalse。</returns>
    Friend Function IsWhiteSpace(line As Byte(), index As Integer) As Boolean
        Dim first = CInt(line(index))
        If first < &H80 Then
            ' 1バイト文字の場合はそのまま判定
            Return Char.IsWhiteSpace(ChrW(first))
        ElseIf first < &HE0 Then
            ' 2バイト文字の場合は次のバイトと組み合わせて判定
            Return Char.IsWhiteSpace(ChrW(((first And &H1F) << 6) Or (line(index + 1) And &H3F)))
        ElseIf first < &HF0 Then
            ' 3バイト文字の場合は次の2バイトと組み合わせて判定
            Return Char.IsWhiteSpace(ChrW(((first And &HF) << 12) Or
                                          ((CInt(line(index + 1)) And &H3F) << 6) Or
                                          (line(index + 2) And &H3F)))
        End If
        Return False
    End Function

    ''' <summary>
    ''' 行番号をカルチャ非依存の文字列に変換します。
    ''' </summary>
    ''' <param name="number">変換対象の行番号。</param>
    ''' <returns>カルチャ非依存の行番号文字列。</returns>
    Friend Function LineNumberText(number As Integer) As String
        Return number.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    ''' <summary>
    ''' 文字列の表示幅を計算します。
    ''' </summary>
    ''' <param name="text">表示幅を計算する文字列。</param>
    ''' <returns>表示幅。</returns>
    Friend Function DisplayWidth(text As String) As Integer
        Dim width = 0
        Dim index = 0
        While index < text.Length
            ' 文字がサロゲートペアかどうかを判定し、長さを決定
            Dim length = If(Char.IsSurrogatePair(text, index), 2, 1)

            ' 文字の表示幅を計算し、合計に加算
            width += CharacterWidth(text, index, length)
            index += length
        End While
        Return width
    End Function

    ''' <summary>
    ''' 文字の表示幅を計算します。
    ''' </summary>
    ''' <param name="text">表示幅を計算する文字列。</param>
    ''' <param name="index">計算を開始する文字のインデックス。</param>
    ''' <param name="length">文字の長さ。</param>
    ''' <returns>文字の表示幅。</returns>
    Private Function CharacterWidth(text As String, index As Integer, length As Integer) As Integer
        Dim value = If(length = 2, Char.ConvertToUtf32(text, index), Convert.ToInt32(text(index)))
        If value = 9 Then
            ' タブ文字の場合は4スペース分の幅を返す
            Return 4
        ElseIf Globalization.CharUnicodeInfo.GetUnicodeCategory(text, index) =
               Globalization.UnicodeCategory.NonSpacingMark Then
            ' 結合文字の場合は幅0を返す
            Return 0
        ElseIf (value >= &H2E80 AndAlso value <= &HA4CF) OrElse
           (value >= &HAC00 AndAlso value <= &HD7A3) OrElse
           (value >= &HFF01 AndAlso value <= &HFF60) OrElse
           (value >= &H1F300 AndAlso value <= &H1FAFF) OrElse
           (value >= &H20000 AndAlso value <= &H3FFFD) Then
            ' CJK文字や絵文字などの幅広文字の場合は幅2を返す
            Return 2
        Else
            ' その他の文字の場合は幅1を返す
            Return 1
        End If
    End Function

    ''' <summary>
    ''' 指定した表示範囲の文字列を切り出し、必要に応じて検索一致や選択範囲の装飾を付与します。
    ''' </summary>
    ''' <param name="text">切り出し対象の文字列。</param>
    ''' <param name="start">表示開始位置（表示幅基準）。</param>
    ''' <param name="width">表示する幅。</param>
    ''' <param name="matchStarts">検索一致開始位置の一覧。</param>
    ''' <param name="matchLength">検索一致文字数。</param>
    ''' <param name="cursorOffset">カーソル位置。</param>
    ''' <param name="selectionStart">選択開始位置。</param>
    ''' <param name="selectionEnd">選択終了位置。</param>
    ''' <returns>装飾を含む切り出し後の文字列。</returns>
    Friend Function Clip(text As String,
                         start As Integer,
                         width As Integer,
                         Optional matchStarts As List(Of Integer) = Nothing,
                         Optional matchLength As Integer = 0,
                         Optional cursorOffset As Integer = -1,
                         Optional selectionStart As Integer = 0,
                         Optional selectionEnd As Integer = 0) As String
        Const reverseStyle As String = "[7m"
        Dim result As New StringBuilder()
        Dim position = 0
        Dim index = 0
        Dim nextMatch = 0
        Dim matchEnd = 0
        Dim activeStyle As String = Nothing

        While index < text.Length
            ' 文字がサロゲートペアかどうかを判定し、長さを決定
            Dim length = If(Char.IsSurrogatePair(text, index), 2, 1)

            ' 文字の表示幅を計算し、次の位置を決定
            Dim size = CharacterWidth(text, index, length)

            ' 文字の表示範囲が指定範囲を超える場合はループを終了
            Dim ending = position + size
            If ending > start + width Then
                Exit While
            End If

            ' 検索一致の範囲を更新
            If matchStarts IsNot Nothing Then
                ' 検索一致の開始位置が現在のインデックスを超えるまで次の一致位置を進める
                While nextMatch < matchStarts.Count AndAlso matchStarts(nextMatch) <= index
                    matchEnd = matchStarts(nextMatch) + matchLength
                    nextMatch += 1
                End While
            End If

            ' 選択範囲や検索一致の装飾を適用するかどうかを判定
            If (matchStarts IsNot Nothing OrElse selectionEnd > 0) AndAlso
               (position >= start OrElse ending > start) Then
                Dim nextStyle As String = Nothing
                ' 選択範囲内の場合は反転表示、検索一致範囲内の場合はカーソル位置に応じた色を適用
                If index >= selectionStart AndAlso index < selectionEnd Then
                    nextStyle = reverseStyle
                ElseIf index < matchEnd Then
                    nextStyle = If(index = cursorOffset, "[97;48;2;22;101;52m", "[30;48;2;216;247;220m")
                End If

                ' 文字の装飾が前回と異なる場合は、エスケープシーケンスを追加して装飾を切り替える
                If activeStyle <> nextStyle Then
                    If activeStyle = reverseStyle Then
                        result.Append(ChrW(27) & "[27m") ' 反転表示を解除
                    ElseIf activeStyle IsNot Nothing AndAlso
                           (nextStyle Is Nothing OrElse nextStyle = reverseStyle) Then
                        result.Append(ChrW(27) & "[39;49m") ' 文字色と背景色をデフォルトに戻す
                    End If
                    ' 次の装飾がある場合はエスケープシーケンスを追加
                    If nextStyle IsNot Nothing Then
                        result.Append(ChrW(27)).Append(nextStyle)
                    End If
                    activeStyle = nextStyle
                End If
            End If

            ' 文字の表示範囲が指定範囲に含まれる場合は、文字を切り出して結果に追加
            If position >= start Then
                If text(index) = ChrW(9) Then
                    result.Append(" "c, size) ' タブ文字はスペースに置換して追加
                ElseIf Char.IsControl(text(index)) Then
                    result.Append("?"c) ' 制御文字は?に置換して追加
                ElseIf length = 1 AndAlso Char.IsSurrogate(text(index)) Then
                    result.Append(ChrW(&HFFFD)) ' サロゲートペアの不正な文字は置換文字に置換して追加
                Else
                    result.Append(text, index, length) ' それ以外の文字はそのまま追加
                End If
            ElseIf ending > start Then
                ' 文字の表示範囲が指定範囲の開始位置を超える場合は、必要に応じてスペースを追加して切り出し位置を調整
                result.Append(" "c, ending - start)
            End If
            position = ending
            index += length
        End While

        ' 文字の装飾が残っている場合は、エスケープシーケンスを追加して装飾を解除
        If activeStyle IsNot Nothing Then
            result.Append(ChrW(27)).Append(If(activeStyle = reverseStyle, "[27m", "[39;49m"))
        End If
        Return result.ToString()
    End Function

End Module

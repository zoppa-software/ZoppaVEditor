Option Strict On
Option Explicit On

Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Text

''' <summary>
''' コンソールエディタの起動、コンソール設定、管理者再起動を制御するエントリポイントモジュールです。
''' </summary>
Module Program

    ''' <summary>
    ''' 標準出力ハンドルを取得します。
    ''' </summary>
    ''' <param name="kind">取得対象の標準ハンドル種別。</param>
    ''' <returns>標準ハンドル。</returns>
    <DllImport("kernel32.dll")>
    Private Function GetStdHandle(kind As Integer) As IntPtr
    End Function

    ''' <summary>
    ''' コンソールモードを取得します。
    ''' </summary>
    ''' <param name="handle">コンソールハンドル。</param>
    ''' <param name="mode">取得したモード値。</param>
    ''' <returns>取得に成功した場合はTrue。</returns>
    <DllImport("kernel32.dll")>
    Private Function GetConsoleMode(handle As IntPtr, ByRef mode As UInteger) As Boolean
    End Function

    ''' <summary>
    ''' コンソールモードを設定します。
    ''' </summary>
    ''' <param name="handle">コンソールハンドル。</param>
    ''' <param name="mode">設定するモード値。</param>
    ''' <returns>設定に成功した場合はTrue。</returns>
    <DllImport("kernel32.dll")>
    Private Function SetConsoleMode(handle As IntPtr, mode As UInteger) As Boolean
    End Function

    ''' <summary>
    ''' 引数を検証し、エディタ実行を開始します。
    ''' </summary>
    ''' <param name="args">コマンドライン引数。</param>
    ''' <returns>終了コード。</returns>
    <STAThread>
    Function Main(args As String()) As Integer
        ' 引数が1つで、かつヘルプオプションが指定されている場合はヘルプを表示して終了
        ' 引数が2つ以上の場合は使用方法を表示して終了
        Dim filePath As String = Nothing
        Dim encodingName As String = Nothing
        Dim parseExitCode = ParseArguments(args, filePath, encodingName)
        If parseExitCode.HasValue Then
            Return parseExitCode.Value
        End If

        ' 対話型ターミナルでない場合はエラーを返す
        If Environment.OSVersion.Platform <> PlatformID.Win32NT OrElse
            Console.IsInputRedirected OrElse
            Console.IsOutputRedirected Then
            Console.Error.WriteLine(GetText(TextKey.InteractiveTerminalRequired))
            Return 1
        End If

        ' 引数が1つの場合は指定されたファイルを開く
        Try
            Return Run(filePath, encodingName)
        Catch ex As Exception When TypeOf ex Is IOException OrElse
            TypeOf ex Is UnauthorizedAccessException OrElse
            TypeOf ex Is ArgumentException
            Console.Error.WriteLine(ex.Message)
            Return 1
        End Try
    End Function

    ''' <summary>
    ''' コマンドライン引数を解析し、ファイルパスとエンコーディング名を取得します。
    ''' </summary>
    ''' <param name="args">コマンドライン引数。</param>
    ''' <param name="filePath">取得したファイルパス。</param>
    ''' <param name="encodingName">取得したエンコーディング名。</param>
    ''' <returns>ヘルプ表示やエラー時は終了コード、正常時はNothing。
    Private Function ParseArguments(args As String(),
                                    ByRef filePath As String,
                                    ByRef encodingName As String) As Integer?
        filePath = Nothing
        encodingName = Nothing

        Dim index As Integer = 0
        While index < args.Length
            Dim arg = args(index)

            ' --help または -h が指定された場合はヘルプを表示して終了
            If arg = "--help" OrElse arg = "-h" Then
                Console.WriteLine(GetText(TextKey.Usage))
                Console.WriteLine()
                Console.WriteLine(GetText(TextKey.HelpContent))
                Return 0
            End If

            ' --encoding オプションが指定された場合は次の引数をエンコーディング名として取得
            If arg = "--encoding" Then
                If index + 1 >= args.Length OrElse args(index + 1).Length = 0 Then
                    Console.Error.WriteLine(GetText(TextKey.Usage))
                    Return 2
                End If

                encodingName = args(index + 1)
                index += 2
                Continue While
            End If

            ' ファイルパスが指定されている場合は二重指定エラーとして使用方法を表示して終了
            If filePath IsNot Nothing Then
                Console.Error.WriteLine(GetText(TextKey.Usage))
                Return 2
            End If

            ' ファイルパスを取得
            filePath = arg
            index += 1
        End While

        Return Nothing
    End Function

    ''' <summary>
    ''' コンソールを初期化し、エディタのメインループを実行します。
    ''' </summary>
    ''' <param name="path">起動時に開くファイルパス。</param>
    ''' <returns>終了コード。</returns>
    Private Function Run(path As String, encodingName As String) As Integer
        ' コンソールモードを取得し、仮想端末シーケンスを有効化する
        Dim output = GetStdHandle(-11)
        Dim originalMode As UInteger
        If Not GetConsoleMode(output, originalMode) OrElse
           Not SetConsoleMode(output, originalMode Or 4UI) Then
            Console.Error.WriteLine(GetText(TextKey.TerminalModeFailed))
            Return 1
        End If

        Dim escape = ChrW(27) & "["
        Dim previousEncoding = Console.OutputEncoding
        Dim previousControlInput = Console.TreatControlCAsInput
        Try
            ' 出力をUTF-8に統一し、Ctrl+Cを入力として扱う
            Console.OutputEncoding = New UTF8Encoding(False)
            Console.TreatControlCAsInput = True

            ' 代替スクリーンバッファへ切り替える
            Console.Write(escape & "?1049h")
            Dim editor As Editor
            If path Is Nothing Then
                editor = New Editor(Nothing, encodingName)
            Else
                ' 読み込みメッセージを表示してファイルを非同期ロードする
                Console.Write(escape & "H" & escape & "2K" & GetText(TextKey.Loading))
                editor = Global.ZoppaVEditor.Editor.LoadAsync(path, encodingName).GetAwaiter().GetResult()
            End If

            ' サロゲートペア入力の前半文字を一時保持する
            Dim pendingSurrogate As Char? = Nothing
            While editor.Running
                ' 画面サイズが2x2以上の場合のみ描画する
                If Console.WindowHeight >= 2 AndAlso Console.WindowWidth >= 2 Then
                    Console.Write(editor.Render(Console.WindowWidth, Console.WindowHeight))
                End If

                ' キー入力を取得し、サロゲートペアを考慮してエディタに渡す
                Dim key = Console.ReadKey(intercept:=True)
                If Char.IsHighSurrogate(key.KeyChar) Then
                    pendingSurrogate = key.KeyChar
                    Continue While
                End If

                Dim inputText As String = Nothing
                ' サロゲートペアを1文字として組み立てる
                If Char.IsLowSurrogate(key.KeyChar) Then
                    If pendingSurrogate.HasValue Then inputText = String.Concat(pendingSurrogate.Value, key.KeyChar)
                ElseIf Not Char.IsControl(key.KeyChar) OrElse key.Key = ConsoleKey.Tab Then
                    inputText = key.KeyChar.ToString()
                End If

                ' サロゲートペアの前半文字をクリアする
                pendingSurrogate = Nothing

                ' キー入力と組み立てた文字列をエディタに渡す
                editor.HandleKey(key, inputText)
            End While
        Finally
            Try
                ' カーソル表示と通常スクリーン復帰、コンソール設定を元に戻す
                Console.Write(escape & "?25h" & escape & "?1049l")
                Console.OutputEncoding = previousEncoding
                Console.TreatControlCAsInput = previousControlInput
            Finally
                SetConsoleMode(output, originalMode)
            End Try
        End Try

        Return 0
    End Function
End Module

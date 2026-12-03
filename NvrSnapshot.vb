Imports System.IO
Imports System.Runtime.InteropServices
Imports HikVisionWrapper

' CSM-Player /snapshot=<file.jpg> /channel=<n> /time=<yyyyMMddHHmmss> <db arguments>
' Saves one frame of a camera's recording at that time (NVR clock), without showing a window, for
' CSM's Net2 Monitor. Writes "OK <file>" or "ERROR <message>" to standard output.
Module NvrSnapshot

    <DllImport("HCNetSDK.dll")>
    Private Function NET_DVR_SetCapturePictureMode(dwCaptureMode As UInteger) As Boolean
    End Function
    Private Const JPEG_MODE As UInteger = 1

    Private Const FirstFrameTimeoutMs As Integer = 12000

    Private Function ArgValue(args As IEnumerable(Of String), name As String) As String
        Dim prefix As String = "/" & name & "="
        Dim arg As String = args.Select(Function(a) a.Trim()).FirstOrDefault(Function(a) a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        Return If(arg Is Nothing, "", arg.Substring(prefix.Length))
    End Function

    Public Function IsRequested(args As IEnumerable(Of String)) As Boolean
        Return ArgValue(args, "snapshot") <> ""
    End Function

    Public Function Run(args As IEnumerable(Of String)) As Integer
        Try
            Dim outFile As String = ArgValue(args, "snapshot")
            Dim channel As Integer
            If Not Integer.TryParse(ArgValue(args, "channel"), channel) OrElse channel <= 0 Then Throw New Exception("no /channel")
            Dim at As DateTime
            If Not DateTime.TryParseExact(ArgValue(args, "time"), "yyyyMMddHHmmss", Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.None, at) Then
                Throw New Exception("no /time (yyyyMMddHHmmss)")
            End If

            Console.WriteLine(RunOnNvr(args, Function(userId) Capture(userId, channel, at, outFile)))
            Return 0
        Catch ex As Exception
            Console.WriteLine("ERROR " & ex.Message.Replace(vbCr, " ").Replace(vbLf, " "))
            Return 1
        End Try
    End Function

    Private Function ToNvrTime(t As DateTime) As CHCNetSDK.NET_DVR_TIME
        Return New CHCNetSDK.NET_DVR_TIME With {
            .dwYear = CUInt(t.Year), .dwMonth = CUInt(t.Month), .dwDay = CUInt(t.Day),
            .dwHour = CUInt(t.Hour), .dwMinute = CUInt(t.Minute), .dwSecond = CUInt(t.Second)}
    End Function

    Private Function Capture(userId As Integer, channel As Integer, at As DateTime, outFile As String) As String
        NET_DVR_SetCapturePictureMode(JPEG_MODE)
        Directory.CreateDirectory(Path.GetDirectoryName(outFile))
        Dim tempFile As String = outFile & ".tmp"
        If File.Exists(tempFile) Then File.Delete(tempFile)

        ' The player decodes into a window; use one off screen, so nothing appears on the desktop
        Using host As New Form With {
            .FormBorderStyle = FormBorderStyle.None,
            .ShowInTaskbar = False,
            .StartPosition = FormStartPosition.Manual,
            .Location = New Drawing.Point(-32000, -32000),
            .Size = New Drawing.Size(704, 396)
        }
            host.Show()

            Dim startTime = ToNvrTime(at)
            Dim stopTime = ToNvrTime(at.AddSeconds(30))
            Dim playHandle As Integer = CHCNetSDK.NET_DVR_PlayBackByTime(userId, channel, startTime, stopTime, host.Handle)
            If playHandle < 0 Then
                Throw New Exception($"no recording for channel {channel} at {at:HH:mm:ss} (HikVision error {CHCNetSDK.NET_DVR_GetLastError()})")
            End If

            Try
                Dim outValue As UInteger = 0
                If Not CHCNetSDK.NET_DVR_PlayBackControl_V40(playHandle, CUInt(CHCNetSDK.NET_DVR_PLAYSTART), IntPtr.Zero, 0, IntPtr.Zero, outValue) Then
                    Throw New Exception($"playback would not start (HikVision error {CHCNetSDK.NET_DVR_GetLastError()})")
                End If

                ' Capturing fails until the first frame has been decoded, so keep trying for a while
                Dim watch As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
                Dim lastError As UInteger = 0
                Do
                    Application.DoEvents()
                    Threading.Thread.Sleep(200)
                    If watch.ElapsedMilliseconds >= 600 Then
                        If CHCNetSDK.NET_DVR_PlayBackCaptureFile(playHandle, tempFile) AndAlso File.Exists(tempFile) AndAlso New FileInfo(tempFile).Length > 0 Then
                            If File.Exists(outFile) Then File.Delete(outFile)
                            File.Move(tempFile, outFile)
                            Return "OK " & outFile
                        End If
                        lastError = CHCNetSDK.NET_DVR_GetLastError()
                    End If
                Loop While watch.ElapsedMilliseconds < FirstFrameTimeoutMs

                Throw New Exception($"no picture from channel {channel} at {at:HH:mm:ss} (HikVision error {lastError})")
            Finally
                CHCNetSDK.NET_DVR_StopPlayBack(playHandle)
                If File.Exists(tempFile) Then
                    Try
                        File.Delete(tempFile)
                    Catch
                    End Try
                End If
            End Try
        End Using
    End Function

End Module

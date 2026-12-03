Imports System.Runtime.InteropServices
Imports HikVisionWrapper
Imports MySqlConnector

' Reads or sets the NVR's clock without opening a window, for CSM's Net2 Monitor:
'   CSM-Player /nvrclock    <db arguments>  reads it
'   CSM-Player /nvrsetclock <db arguments>  sets it to this PC's time, then reads it back
' Takes the same /db... arguments as the player and writes one line to standard output:
'   OK <seconds the NVR is ahead of this PC (negative = behind)> <NVR time yyyy-MM-dd HH:mm:ss>
'   ERROR <message>
Module NvrClock

    Private Function HasFlag(args As IEnumerable(Of String), flag As String) As Boolean
        Return args.Any(Function(a) a.Trim().Equals(flag, StringComparison.OrdinalIgnoreCase))
    End Function

    Public Function IsRequested(args As IEnumerable(Of String)) As Boolean
        Return HasFlag(args, "/nvrclock") OrElse HasFlag(args, "/nvrsetclock")
    End Function

    Public Function Run(args As IEnumerable(Of String)) As Integer
        Try
            Dim setClock As Boolean = HasFlag(args, "/nvrsetclock")
            Console.WriteLine(RunOnNvr(args, Function(userId)
                                                 If setClock Then SetNvrTime(userId)
                                                 Return ReadNvrTime(userId)
                                             End Function))
            Return 0
        Catch ex As Exception
            Console.WriteLine("ERROR " & ex.Message.Replace(vbCr, " ").Replace(vbLf, " "))
            Return 1
        End Try
    End Function

    ' Logs in to the NVR from the config_user row named by the /db... arguments, runs work with the
    ' login and logs out again. Shared by /nvrclock, /nvrsetclock and /snapshot.
    Friend Function RunOnNvr(args As IEnumerable(Of String), work As Func(Of Integer, String)) As String
        Dim db As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"dbserver", "localhost"}, {"dbport", "3306"}, {"dbuser", "user"}, {"dbpass", ""}, {"dbname", "csm"}}
        For Each raw As String In args
            Dim arg As String = raw.Trim()
            Dim eq As Integer = arg.IndexOf("="c)
            If arg.StartsWith("/") AndAlso eq > 1 Then
                Dim key As String = arg.Substring(1, eq - 1)
                If db.ContainsKey(key) Then db(key) = arg.Substring(eq + 1)
            End If
        Next

        ' The NVR's address and login, from the one config_user row (the same row the player uses)
        Dim ip As String, user As String, pass As String, port As Short
        Using conn As New MySqlConnection($"Server={db("dbserver")};Port={db("dbport")};Database={db("dbname")};Uid={db("dbuser")};Pwd={db("dbpass")};")
            conn.Open()
            Using cmd As New MySqlCommand("SELECT nvr_ip, nvr_port, nvr_user, nvr_password FROM config_user LIMIT 1", conn)
                Using r As MySqlDataReader = cmd.ExecuteReader()
                    If Not r.Read() Then Throw New Exception("no NVR settings in config_user")
                    ip = r("nvr_ip").ToString().Trim()
                    port = Convert.ToInt16(r("nvr_port"))
                    user = r("nvr_user").ToString()
                    pass = r("nvr_password").ToString()
                End Using
            End Using
        End Using
        If ip = "" Then Throw New Exception("no NVR address set")

        If Not CHCNetSDK.NET_DVR_Init() Then Throw New Exception("HikVision SDK could not start")
        Try
            CHCNetSDK.NET_DVR_SetConnectTime(3000, 1)
            Dim deviceInfo As New CHCNetSDK.NET_DVR_DEVICEINFO_V30()
            Dim userId As Integer = CHCNetSDK.NET_DVR_Login_V30(ip, port, user, pass, deviceInfo)
            If userId < 0 Then Throw New Exception($"login to {ip} failed (HikVision error {CHCNetSDK.NET_DVR_GetLastError()})")
            Try
                Return work(userId)
            Finally
                CHCNetSDK.NET_DVR_Logout(userId)
            End Try
        Finally
            CHCNetSDK.NET_DVR_Cleanup()
        End Try
    End Function

    Private Function ReadNvrTime(userId As Integer) As String
        Dim size As Integer = Marshal.SizeOf(GetType(CHCNetSDK.NET_DVR_TIME))
        Dim ptr As IntPtr = Marshal.AllocHGlobal(size)
        Try
            Dim returned As UInteger = 0
            If Not CHCNetSDK.NET_DVR_GetDVRConfig(userId, CHCNetSDK.NET_DVR_GET_TIMECFG, 0, ptr, CUInt(size), returned) Then
                Throw New Exception($"could not read the NVR clock (HikVision error {CHCNetSDK.NET_DVR_GetLastError()})")
            End If
            Dim pcNow As DateTime = DateTime.Now
            Dim t = CType(Marshal.PtrToStructure(ptr, GetType(CHCNetSDK.NET_DVR_TIME)), CHCNetSDK.NET_DVR_TIME)
            Dim nvrNow As New DateTime(CInt(t.dwYear), CInt(t.dwMonth), CInt(t.dwDay), CInt(t.dwHour), CInt(t.dwMinute), CInt(t.dwSecond))
            Dim offset As Integer = CInt(Math.Round((nvrNow - pcNow).TotalSeconds))
            Return $"OK {offset} {nvrNow:yyyy-MM-dd HH:mm:ss}"
        Finally
            Marshal.FreeHGlobal(ptr)
        End Try
    End Function

    ' Sets the NVR to this PC's local time. The NVR keeps whole seconds, so wait for the next second to start.
    Private Sub SetNvrTime(userId As Integer)
        Dim wait As Integer = 1000 - DateTime.Now.Millisecond
        If wait < 1000 Then Threading.Thread.Sleep(wait)
        Dim now As DateTime = DateTime.Now
        Dim t As New CHCNetSDK.NET_DVR_TIME With {
            .dwYear = CUInt(now.Year), .dwMonth = CUInt(now.Month), .dwDay = CUInt(now.Day),
            .dwHour = CUInt(now.Hour), .dwMinute = CUInt(now.Minute), .dwSecond = CUInt(now.Second)}
        Dim size As Integer = Marshal.SizeOf(GetType(CHCNetSDK.NET_DVR_TIME))
        Dim ptr As IntPtr = Marshal.AllocHGlobal(size)
        Try
            Marshal.StructureToPtr(t, ptr, False)
            If Not CHCNetSDK.NET_DVR_SetDVRConfig(userId, CHCNetSDK.NET_DVR_SET_TIMECFG, 0, ptr, CUInt(size)) Then
                Dim code As UInteger = CHCNetSDK.NET_DVR_GetLastError()
                Throw New Exception($"could not set the NVR clock (HikVision error {code}{If(code = 2UI,": this NVR login isn't allowed to change the time", "")})")
            End If
        Finally
            Marshal.FreeHGlobal(ptr)
        End Try
    End Sub

End Module

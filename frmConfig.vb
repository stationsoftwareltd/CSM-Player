Imports System.Runtime.InteropServices
Imports DevExpress.XtraTreeList.Nodes
Imports HikVisionWrapper
Imports MySqlConnector

Public Class frmConfig
    Private m_lUserID As Integer = -1
    ' Tracks the live preview stream on the config screen
    Private m_lRealHandlePreview As Integer = -1
    Public Property DBConnectionString As String

    ' --- 1. LOAD THE DATA ON STARTUP ---
    Private Sub frmConfig_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        Me.Text &= $" - v{My.Application.Info.Version.ToString()}"
        Try
            Using conn As New MySqlConnection(DBConnectionString)
                conn.Open()

                Dim query As String = "SELECT nvr_ip, nvr_port, nvr_user, nvr_password, cctv_width, cctv_height FROM config_user LIMIT 1"

                Using cmd As New MySqlCommand(query, conn)
                    Using reader As MySqlDataReader = cmd.ExecuteReader()
                        If reader.Read() Then
                            ' Populate the textboxes with the existing data
                            tbNVRIP.Text = reader("nvr_ip").ToString()
                            tbPort.Text = reader("nvr_port").ToString()
                            tbUsername.Text = reader("nvr_user").ToString()
                            tbPassword.Text = reader("nvr_password").ToString()

                            If Not IsDBNull(reader("cctv_width")) Then tbWidth.Text = reader("cctv_width").ToString()
                            If Not IsDBNull(reader("cctv_height")) Then tbHeight.Text = reader("cctv_height").ToString()
                        End If
                    End Using
                End Using
            End Using
        Catch ex As Exception
            MessageBox.Show($"Failed to load existing config: {ex.Message}", "Database Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    ' --- 2. TEST THE NVR LOGIN ---
    Private Sub butLogin_Click(sender As Object, e As EventArgs) Handles butLogin.Click
        ' If we are already logged in from a previous click, log out first
        If m_lUserID >= 0 Then
            CHCNetSDK.NET_DVR_Logout(m_lUserID)
            m_lUserID = -1
        End If

        ' Clear the TreeList so it starts fresh
        TreeListCameras.ClearNodes()

        Dim ip As String = tbNVRIP.Text
        Dim port As Integer

        ' Parse as Integer and validate standard network port bounds
        If Not Integer.TryParse(tbPort.Text, port) OrElse port < 1 OrElse port > 65535 Then
            MessageBox.Show("Please enter a valid Port Number (1-65535).", "Invalid Port", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If

        Dim user As String = tbUsername.Text
        Dim pass As String = tbPassword.Text

        ' Attempt the login
        Dim deviceInfo As New CHCNetSDK.NET_DVR_DEVICEINFO_V30()
        m_lUserID = CHCNetSDK.NET_DVR_Login_V30(ip, port, user, pass, deviceInfo)

        If m_lUserID < 0 Then
            Dim errorCode As UInteger = CHCNetSDK.NET_DVR_GetLastError()
            MessageBox.Show($"Login failed! Error Code: {errorCode}", "Test Login", MessageBoxButtons.OK, MessageBoxIcon.Error)
        Else
            LoadCameras(deviceInfo)
        End If
    End Sub

    ' --- 3. SAVE THE CONFIGURATION ---
    Private Sub butSave_Click(sender As Object, e As EventArgs) Handles butSave.Click
        Try
            Using conn As New MySqlConnection(DBConnectionString)
                conn.Open()

                ' We use parameterized queries to prevent SQL injection and parsing errors
                Dim query As String = "UPDATE config_user SET nvr_ip=@ip, nvr_port=@port, nvr_user=@user, nvr_password=@pass, cctv_width=@width, cctv_height=@height"

                Using cmd As New MySqlCommand(query, conn)
                    cmd.Parameters.AddWithValue("@ip", tbNVRIP.Text)
                    cmd.Parameters.AddWithValue("@port", tbPort.Text)
                    cmd.Parameters.AddWithValue("@user", tbUsername.Text)
                    cmd.Parameters.AddWithValue("@pass", tbPassword.Text)

                    ' Safely parse the dimensions (fallback to 800x600 if they typed letters)
                    Dim width As Integer = 800
                    Integer.TryParse(tbWidth.Text, width)
                    cmd.Parameters.AddWithValue("@width", width)

                    Dim height As Integer = 600
                    Integer.TryParse(tbHeight.Text, height)
                    cmd.Parameters.AddWithValue("@height", height)

                    cmd.ExecuteNonQuery()
                End Using
            End Using

            MessageBox.Show("Configuration saved successfully to the database!", "Save Complete", MessageBoxButtons.OK, MessageBoxIcon.Information)

        Catch ex As Exception
            MessageBox.Show($"Failed to save config: {ex.Message}", "Database Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    Public Sub LoadCameras(ByRef deviceInfo As CHCNetSDK.NET_DVR_DEVICEINFO_V30)
        ' --- 1. LOAD DESCRIPTIONS FROM DATABASE ---
        Dim cameraDescriptions As New Dictionary(Of Integer, String)()
        Try
            Using conn As New MySqlConnection(DBConnectionString)
                conn.Open()
                Dim query As String = "SELECT physical_id, description FROM config_camera"
                Using cmd As New MySqlCommand(query, conn)
                    Using reader As MySqlDataReader = cmd.ExecuteReader()
                        While reader.Read()
                            Dim id As Integer = Convert.ToInt32(reader("physical_id"))
                            Dim desc As String = reader("description").ToString()
                            cameraDescriptions(id) = desc
                        End While
                    End Using
                End Using
            End Using
        Catch ex As Exception
            Console.WriteLine("Could not load descriptions: " & ex.Message)
        End Try

        ' --- NEW: 2. LOAD GATE ASSIGNMENTS FROM DATABASE ---
        Dim g1in As Integer = 0
        Dim g1out As Integer = 0
        Dim g2in As Integer = 0
        Dim g2out As Integer = 0

        Try
            Using conn As New MySqlConnection(DBConnectionString)
                conn.Open()
                ' Pull the saved channels from the config_net2 table
                Dim queryConfig As String = "SELECT gate1in, gate1out, gate2in, gate2out FROM config_net2 LIMIT 1"
                Using cmd As New MySqlCommand(queryConfig, conn)
                    Using reader As MySqlDataReader = cmd.ExecuteReader()
                        If reader.Read() Then
                            If Not IsDBNull(reader("gate1in")) Then g1in = Convert.ToInt32(reader("gate1in"))
                            If Not IsDBNull(reader("gate1out")) Then g1out = Convert.ToInt32(reader("gate1out"))
                            If Not IsDBNull(reader("gate2in")) Then g2in = Convert.ToInt32(reader("gate2in"))
                            If Not IsDBNull(reader("gate2out")) Then g2out = Convert.ToInt32(reader("gate2out"))
                        End If
                    End Using
                End Using
            End Using
        Catch ex As Exception
            Console.WriteLine("Could not load net2 gate assignments: " & ex.Message)
        End Try

        ' 3. Set up the Columns
        TreeListCameras.Columns.Clear()

        Dim colName = TreeListCameras.Columns.Add()
        colName.Caption = "Camera Name"
        colName.VisibleIndex = 0
        colName.OptionsColumn.AllowEdit = False

        Dim colChannel = TreeListCameras.Columns.Add()
        colChannel.Caption = "Channel ID"
        colChannel.VisibleIndex = 1
        colChannel.Visible = False

        Dim colDesc = TreeListCameras.Columns.Add()
        colDesc.Caption = "Description"
        colDesc.VisibleIndex = 2
        colDesc.OptionsColumn.AllowEdit = True

        ' --- NEW: 4. SETUP THE GATE DROPDOWN COLUMN ---
        Dim colGate = TreeListCameras.Columns.Add()
        colGate.Caption = "Gate Assignment"
        colGate.VisibleIndex = 3
        colGate.Visible = True
        colGate.OptionsColumn.AllowEdit = True

        ' Create the combo box for the column
        Dim repoGateCombo As New DevExpress.XtraEditors.Repository.RepositoryItemComboBox()
        repoGateCombo.Items.AddRange({"Not assigned", "Gate 1 (IN)", "Gate 1 (OUT)", "Gate 2 (IN)", "Gate 2 (OUT)"})
        repoGateCombo.TextEditStyle = DevExpress.XtraEditors.Controls.TextEditStyles.DisableTextEditor
        TreeListCameras.RepositoryItems.Add(repoGateCombo)
        colGate.ColumnEdit = repoGateCombo

        ' 5. Clear old data and initialize the root node (Note the 4 elements now!)
        TreeListCameras.ClearNodes()
        Dim rootNodeData As Object() = {"Hikvision NVR", "Root", "", ""}

        ' Keeping the strict casting for the root node as required
        Dim rootNode = TreeListCameras.AppendNode(rootNodeData, CType(Nothing, TreeListNode))

        ' 6. Query the NVR for the active IP channels
        Dim ipParaCfg As New CHCNetSDK.NET_DVR_IPPARACFG_V40()
        Dim size As Integer = Marshal.SizeOf(ipParaCfg)
        Dim ptrIpParaCfg As IntPtr = Marshal.AllocHGlobal(size)
        Marshal.StructureToPtr(ipParaCfg, ptrIpParaCfg, False)
        Dim bytesReturned As UInteger = 0

        Dim success As Boolean = CHCNetSDK.NET_DVR_GetDVRConfig(m_lUserID, 1062, 0, ptrIpParaCfg, CType(size, UInteger), bytesReturned)

        If success Then
            ipParaCfg = CType(Marshal.PtrToStructure(ptrIpParaCfg, GetType(CHCNetSDK.NET_DVR_IPPARACFG_V40)), CHCNetSDK.NET_DVR_IPPARACFG_V40)

            Dim startDChan As Integer = deviceInfo.byStartDChan
            If startDChan < 33 Then startDChan = 33
            Dim totalIpChannels As Integer = deviceInfo.byIPChanNum + (CInt(deviceInfo.byHighDChanNum) * 256)

            ' 7. Loop through the slots and filter for active cameras
            For i As Integer = 0 To totalIpChannels - 1
                If i < ipParaCfg.struIPDevInfo.Length Then
                    If ipParaCfg.struIPDevInfo(i).byEnable = 1 Then
                        Dim channelNum As Integer = startDChan + i

                        ' Get Online Status
                        Dim isOnline As Boolean = False
                        Try
                            isOnline = (ipParaCfg.struStreamMode(i).uGetStream.byUnion(0) = 1)
                        Catch ex As Exception
                            isOnline = True
                        End Try

                        Dim cameraName As String = If(isOnline, $"IP Camera {channelNum}", $"IP Camera {channelNum} (Offline)")

                        ' Look up the Description
                        Dim currentDesc As String = ""
                        If cameraDescriptions.ContainsKey(channelNum) Then
                            currentDesc = cameraDescriptions(channelNum)
                        End If

                        ' --- NEW: Look up the Gate Assignment ---
                        Dim gateStatus As String = "Not assigned"
                        If channelNum = g1in Then gateStatus = "Gate 1 (IN)"
                        If channelNum = g1out Then gateStatus = "Gate 1 (OUT)"
                        If channelNum = g2in Then gateStatus = "Gate 2 (IN)"
                        If channelNum = g2out Then gateStatus = "Gate 2 (OUT)"

                        ' Add all FOUR columns to the TreeList
                        Dim camNode = TreeListCameras.AppendNode(New Object() {cameraName, channelNum, currentDesc, gateStatus}, rootNode)
                        camNode.Tag = isOnline
                    End If
                End If
            Next
        End If

        Marshal.FreeHGlobal(ptrIpParaCfg)
        TreeListCameras.ExpandAll()
        TreeListCameras.BestFitColumns()
    End Sub

    ' Message shown over the preview box when the live view can't start (the SDK draws over it when it plays)
    Private m_previewMessage As Label

    Private Sub ShowPreviewMessage(text As String)
        If m_previewMessage Is Nothing Then
            m_previewMessage = New Label With {
                .Dock = DockStyle.Fill,
                .TextAlign = ContentAlignment.MiddleCenter,
                .ForeColor = Color.White,
                .BackColor = Color.Black,
                .Font = New Font(Me.Font.FontFamily, 10.0F)
            }
            pictureBoxPreview.Controls.Add(m_previewMessage)
        End If
        m_previewMessage.Text = text
        m_previewMessage.Visible = text <> ""
    End Sub

    Private Shared Function HikErrorText(code As UInteger) As String
        Select Case code
            Case 4 : Return "channel number not valid on this NVR"
            Case 7 : Return "could not connect to the NVR"
            Case 10 : Return "timed out receiving the video"
            Case 23 : Return "not supported by this device"
            Case 64, 65 : Return "the HikVision player files (PlayCtrl.dll etc.) could not be loaded"
            Case 416, 418 : Return "no video stream from the camera"
            Case Else : Return "see the HikVision SDK error list"
        End Select
    End Function

    Private Sub StopLivePreview()
        If m_lRealHandlePreview >= 0 Then
            CHCNetSDK.NET_DVR_StopRealPlay(m_lRealHandlePreview)
            m_lRealHandlePreview = -1
        End If
        ShowPreviewMessage("")
        If m_previewCheck IsNot Nothing Then m_previewCheck.Stop()
        SetPreviewStatus("")

        ' Force the picture box to clear the old frozen frame
        pictureBoxPreview.Invalidate()
    End Sub

    Private Sub StartLivePreview(channelId As Integer, Optional mainOnly As Boolean = False)
        StopLivePreview()
        If Not mainOnly Then m_subResult = ""
        m_codecs = CodecText(channelId)

        ' Sub stream first (faster, lower resolution); some cameras (e.g. added to the NVR over ONVIF, or with the
        ' sub stream switched off) only have a main stream, so fall back to that - the main player uses it too.
        Dim errorCode As UInteger = 0
        For Each streamType As UInteger In If(mainOnly, {0UI}, {1UI, 0UI}) ' 1 = Sub Stream, 0 = Main Stream
            Dim previewInfo As New CHCNetSDK.NET_DVR_PREVIEWINFO()
            previewInfo.lChannel = channelId
            previewInfo.dwStreamType = streamType
            previewInfo.dwLinkMode = 0   ' 0 = TCP
            previewInfo.bBlocked = True
            previewInfo.hPlayWnd = pictureBoxPreview.Handle

            m_previewBytes = 0
            m_lRealHandlePreview = CHCNetSDK.NET_DVR_RealPlay_V40(m_lUserID, previewInfo, m_previewDataCallback, IntPtr.Zero)
            If m_lRealHandlePreview >= 0 Then
                m_previewChannel = channelId
                m_previewStream = If(streamType = 0UI, "main", "sub")
                SetPreviewStatus($"channel {channelId} {m_previewStream} stream: connecting...")
                If m_previewCheck Is Nothing Then
                    m_previewCheck = New Timer With {.Interval = 5000}
                    AddHandler m_previewCheck.Tick, AddressOf PreviewCheck_Tick
                End If
                m_previewCheck.Stop()
                m_previewCheck.Start()
                Return
            End If
            errorCode = CHCNetSDK.NET_DVR_GetLastError()
            Console.WriteLine($"[PREVIEW ERROR] Stream type {streamType} failed on channel {channelId}. Code: {errorCode}")
        Next

        ShowPreviewMessage($"No live view for channel {channelId}: HikVision error {errorCode} ({HikErrorText(errorCode)})")
        SetPreviewStatus($"channel {channelId}: HikVision error {errorCode}")
    End Sub

    ' --- Preview diagnostics: is the NVR sending video, and is the HikVision player drawing it? ---
    Private m_previewBytes As Long
    Private m_previewChannel As Integer
    Private m_previewStream As String = ""
    Private m_previewCheck As Timer
    Private m_baseTitle As String
    Private m_codecs As String = ""     ' e.g. "main H.265, sub H.264"
    Private m_subResult As String = ""  ' what happened on the sub stream before falling back to main

    ' The camera's video format for its main and sub streams, as the NVR reports it
    Private Function CodecText(channelId As Integer) As String
        Try
            Dim size As Integer = Marshal.SizeOf(GetType(CHCNetSDK.NET_DVR_COMPRESSIONCFG_V30))
            Dim ptr As IntPtr = Marshal.AllocHGlobal(size)
            Try
                Dim returned As UInteger = 0
                If Not CHCNetSDK.NET_DVR_GetDVRConfig(m_lUserID, CHCNetSDK.NET_DVR_GET_COMPRESSCFG_V30, channelId, ptr, CType(size, UInteger), returned) Then
                    Return $"codec unknown (error {CHCNetSDK.NET_DVR_GetLastError()})"
                End If
                Dim cfg = CType(Marshal.PtrToStructure(ptr, GetType(CHCNetSDK.NET_DVR_COMPRESSIONCFG_V30)), CHCNetSDK.NET_DVR_COMPRESSIONCFG_V30)
                Return $"main {EncName(cfg.struNormHighRecordPara.byVideoEncType)}, sub {EncName(cfg.struNetPara.byVideoEncType)}"
            Finally
                Marshal.FreeHGlobal(ptr)
            End Try
        Catch ex As Exception
            Return "codec unknown"
        End Try
    End Function

    Private Shared Function EncName(t As Byte) As String
        Select Case t
            Case 0 : Return "Hik H.264"
            Case 1 : Return "H.264"
            Case 2 : Return "MPEG4"
            Case 7 : Return "MJPEG"
            Case 8 : Return "MPEG2"
            Case 9 : Return "SVAC"
            Case 10 : Return "H.265"
            Case &HFE : Return "auto"
            Case Else : Return $"type {t}"
        End Select
    End Function
    ' Kept in a field so the garbage collector can't free it while the SDK still calls it
    Private ReadOnly m_previewDataCallback As CHCNetSDK.REALDATACALLBACK = AddressOf PreviewData

    Private Sub PreviewData(lRealHandle As Integer, dwDataType As UInteger, ByRef pBuffer As Byte, dwBufSize As UInteger, pUser As IntPtr)
        If dwDataType <> 1UI Then System.Threading.Interlocked.Add(m_previewBytes, CLng(dwBufSize)) ' 1 = stream header
    End Sub

    <DllImport("PlayCtrl.dll")>
    Private Shared Function PlayM4_GetPlayedFrames(nPort As Integer) As UInteger
    End Function

    <DllImport("PlayCtrl.dll")>
    Private Shared Function PlayM4_GetLastError(nPort As Integer) As UInteger
    End Function

    Private Sub SetPreviewStatus(text As String)
        If m_baseTitle Is Nothing Then m_baseTitle = Me.Text
        Me.Text = If(text = "", m_baseTitle, $"{m_baseTitle} - preview {text}")
    End Sub

    Private Sub PreviewCheck_Tick(sender As Object, e As EventArgs)
        m_previewCheck.Stop()
        If m_lRealHandlePreview < 0 Then Return

        Dim kb As Long = System.Threading.Interlocked.Read(m_previewBytes) \ 1024
        Dim frames As Long = -1, playErr As Long = -1, port As Integer = -1
        Try
            port = CHCNetSDK.NET_DVR_GetRealPlayerIndex(m_lRealHandlePreview)
            If port >= 0 Then
                Dim played As UInteger = PlayM4_GetPlayedFrames(port)
                frames = If(played = UInteger.MaxValue, -1L, CLng(played)) ' 0xFFFFFFFF = the player isn't playing
                playErr = PlayM4_GetLastError(port)
            End If
        Catch ex As Exception
            Console.WriteLine($"[PREVIEW] PlayCtrl check failed: {ex.Message}")
        End Try

        Dim where As String = $"Channel {m_previewChannel} ({m_previewStream} stream)"
        Dim result As String = $"{m_previewStream} {kb:N0} KB / {If(frames < 0, "not decoding", frames.ToString("N0") & " frames")}"
        SetPreviewStatus($"channel {m_previewChannel} ({m_codecs}): {If(m_subResult = "", "", m_subResult & "; ")}{result} (player port {port}, error {playErr})")

        ' The sub stream isn't showing: try the main stream (the one the main player uses)
        If frames <= 0 AndAlso m_previewStream = "sub" Then
            Dim channel As Integer = m_previewChannel
            Dim subResult As String = result
            StartLivePreview(channel, mainOnly:=True)
            m_subResult = subResult
            Return
        End If

        If kb = 0 Then
            ShowPreviewMessage($"{where}: connected, but the NVR sent no video in 5 seconds (NVR error {CHCNetSDK.NET_DVR_GetLastError()}). Check the camera shows live view on the NVR itself.")
        ElseIf frames <= 0 Then
            ShowPreviewMessage($"{where}: {kb:N0} KB of video received but none of it could be shown ({m_codecs}; player error {playErr}). The camera may use a video format (e.g. H.265+/Smart Codec) the player can't decode, or the PC's graphics can't display it.")
        End If
    End Sub

    Private Sub TreeListCameras_CellValueChanged(sender As Object, e As DevExpress.XtraTreeList.CellValueChangedEventArgs) Handles TreeListCameras.CellValueChanged
        If e.Node.ParentNode Is Nothing Then Return ' Ignore the root node

        Dim channelID As Integer = Convert.ToInt32(e.Node.GetValue(1))

        ' --- HANDLE DESCRIPTION CHANGES ---
        If e.Column.Caption = "Description" Then
            Dim newDescription As String = e.Value.ToString()
            Try
                Using conn As New MySqlConnection(DBConnectionString)
                    conn.Open()
                    Dim checkQuery As String = "SELECT COUNT(*) FROM config_camera WHERE physical_id = @id"
                    Dim exists As Boolean = False

                    Using checkCmd As New MySqlCommand(checkQuery, conn)
                        checkCmd.Parameters.AddWithValue("@id", channelID)
                        exists = (Convert.ToInt32(checkCmd.ExecuteScalar()) > 0)
                    End Using

                    Dim saveQuery As String = If(exists,
                        "UPDATE config_camera SET description = @desc WHERE physical_id = @id",
                        "INSERT INTO config_camera (physical_id, description) VALUES (@id, @desc)")

                    Using saveCmd As New MySqlCommand(saveQuery, conn)
                        saveCmd.Parameters.AddWithValue("@id", channelID)
                        saveCmd.Parameters.AddWithValue("@desc", newDescription)
                        saveCmd.ExecuteNonQuery()
                    End Using
                End Using
            Catch ex As Exception
                MessageBox.Show($"Failed to save description: {ex.Message}", "Database Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try

            ' --- NEW: HANDLE GATE ASSIGNMENT CHANGES ---
        ElseIf e.Column.Caption = "Gate Assignment" Then
            Dim selectedGate As String = e.Value.ToString()

            Try
                Using conn As New MySqlConnection(DBConnectionString)
                    conn.Open()

                    ' 1. Wipe previous assignments for this specific camera
                    ' This ensures a camera isn't accidentally assigned to multiple gates at once
                    Dim sqlClear As String = "UPDATE config_net2 SET gate1in = 0 WHERE gate1in = @id; " &
                                             "UPDATE config_net2 SET gate1out = 0 WHERE gate1out = @id; " &
                                             "UPDATE config_net2 SET gate2in = 0 WHERE gate2in = @id; " &
                                             "UPDATE config_net2 SET gate2out = 0 WHERE gate2out = @id;"
                    Using cmdClear As New MySqlCommand(sqlClear, conn)
                        cmdClear.Parameters.AddWithValue("@id", channelID)
                        cmdClear.ExecuteNonQuery()
                    End Using

                    ' 2. Save the new assignment
                    If selectedGate <> "Not assigned" Then
                        Dim targetField As String = ""
                        Select Case selectedGate
                            Case "Gate 1 (IN)" : targetField = "gate1in"
                            Case "Gate 1 (OUT)" : targetField = "gate1out"
                            Case "Gate 2 (IN)" : targetField = "gate2in"
                            Case "Gate 2 (OUT)" : targetField = "gate2out"
                        End Select

                        If targetField <> "" Then
                            ' Update the single config_net2 record
                            Dim sqlUpdate As String = $"UPDATE config_net2 SET {targetField} = @id"
                            Using cmdUpdate As New MySqlCommand(sqlUpdate, conn)
                                cmdUpdate.Parameters.AddWithValue("@id", channelID)
                                cmdUpdate.ExecuteNonQuery()
                            End Using
                        End If
                    End If
                End Using
            Catch ex As Exception
                MessageBox.Show($"Failed to save gate assignment: {ex.Message}", "Database Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End If
    End Sub

    Private Sub TreeListCameras_NodeCellStyle(sender As Object, e As DevExpress.XtraTreeList.GetCustomNodeCellStyleEventArgs) Handles TreeListCameras.NodeCellStyle
        ' Only apply colors to the actual camera nodes, not the main root folder
        If e.Node IsNot Nothing AndAlso e.Node.ParentNode IsNot Nothing Then

            ' Read the status we tucked away in the Tag
            If e.Node.Tag IsNot Nothing Then
                Dim isOnline As Boolean = CBool(e.Node.Tag)

                If isOnline Then
                    ' Online = Soft Green background with standard text
                    e.Appearance.BackColor = System.Drawing.Color.FromArgb(200, 255, 200)
                    e.Appearance.ForeColor = System.Drawing.Color.Black
                Else
                    ' Offline = White background with grayed-out text
                    e.Appearance.BackColor = System.Drawing.Color.White
                    e.Appearance.ForeColor = System.Drawing.Color.Gray
                End If
            End If

        End If
    End Sub

    Private Sub TreeListCameras_FocusedNodeChanged(sender As Object, e As DevExpress.XtraTreeList.FocusedNodeChangedEventArgs) Handles TreeListCameras.FocusedNodeChanged
        ' Ignore clicks on the main "Hikvision NVR" root folder
        If e.Node Is Nothing OrElse e.Node.ParentNode Is Nothing Then
            StopLivePreview()
            ShowPreviewMessage("Click a camera above to see its live view")
            Return
        End If

        ' Only attempt to play if our Tag confirms the camera is online
        If e.Node.Tag IsNot Nothing AndAlso CBool(e.Node.Tag) = True Then

            Dim channelID As Integer
            If Integer.TryParse(e.Node.GetValue(1).ToString(), channelID) Then
                StartLivePreview(channelID)
            End If

        Else
            ' The NVR lists the camera as offline; try it anyway, and say so if it doesn't play
            Dim channelID As Integer
            If Integer.TryParse(e.Node.GetValue(1).ToString(), channelID) Then
                StartLivePreview(channelID) ' shows the HikVision error if it can't play
            Else
                StopLivePreview()
            End If
        End If
    End Sub

    Private Sub frmConfig_FormClosing(sender As Object, e As FormClosingEventArgs) Handles MyBase.FormClosing
        StopLivePreview()

        If m_lUserID >= 0 Then
            CHCNetSDK.NET_DVR_Logout(m_lUserID)
            m_lUserID = -1
        End If
    End Sub
End Class
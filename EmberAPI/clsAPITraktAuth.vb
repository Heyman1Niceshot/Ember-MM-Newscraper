' ################################################################################
' #                             EMBER MEDIA MANAGER                              #
' ################################################################################
' ################################################################################
' # This file is part of Ember Media Manager.                                    #
' #                                                                              #
' # Ember Media Manager is free software: you can redistribute it and/or modify  #
' # it under the terms of the GNU General Public License as published by         #
' # the Free Software Foundation, either version 3 of the License, or            #
' # (at your option) any later version.                                          #
' #                                                                              #
' # Ember Media Manager is distributed in the hope that it will be useful,       #
' # but WITHOUT ANY WARRANTY; without even the implied warranty of               #
' # MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the                #
' # GNU General Public License for more details.                                 #
' #                                                                              #
' # You should have received a copy of the GNU General Public License            #
' # along with Ember Media Manager.  If not, see <http://www.gnu.org/licenses/>. #
' ################################################################################

Imports System.Drawing
Imports System.Net.Http
Imports System.Text
Imports System.Threading
Imports System.Windows.Forms
Imports Newtonsoft.Json
Imports NLog

''' <summary>
''' Trakt sign-in shared by all Trakt modules (Trakt interface, Trakt movie and TV scrapers).
''' Since late 2025 Trakt only lets a user sign in to an app they own (or were invited to), so every user
''' creates their own free Trakt API app and enters its Client ID here. Sign-in uses Trakt's device code flow
''' on auth.trakt.tv, which needs no Client Secret and no redirect. The tokens are stored once and used by all modules.
''' </summary>
Public Class TraktAuth

#Region "Fields"

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

    Private Const SettingsSection As String = "Trakt"
    Private Const AuthBaseUrl As String = "https://auth.trakt.tv"
    Private Const OobRedirect As String = "urn:ietf:wg:oauth:2.0:oob"
    Public Const NewAppUrl As String = "https://app.trakt.tv/settings/apps/api/new"
    Public Const AppsUrl As String = "https://app.trakt.tv/settings/apps/api"

    Private Shared ReadOnly _lock As New Object
    'set when the user closed the sign-in dialog without signing in, so the modules don't ask again and again in this session
    Private Shared _bDeclined As Boolean

#End Region 'Fields

#Region "Nested Types"

    Public Class Tokens
        Public Property AccessToken As String = String.Empty
        Public Property RefreshToken As String = String.Empty
        Public Property ExpiresInSeconds As Integer
        Public Property CreatedAt As Date = Date.MinValue

        Public ReadOnly Property IsValid As Boolean
            Get
                Return Not String.IsNullOrEmpty(AccessToken) AndAlso ExpiresInSeconds > 0
            End Get
        End Property

        ''' <summary>
        ''' True when the token is expired or will expire within the next hour
        ''' </summary>
        Public ReadOnly Property IsExpired As Boolean
            Get
                Return Not IsValid OrElse CreatedAt.AddSeconds(ExpiresInSeconds) < Date.UtcNow.AddHours(1)
            End Get
        End Property
    End Class

    Private Class TokenResponse
        <JsonProperty("access_token")> Public Property AccessToken As String
        <JsonProperty("refresh_token")> Public Property RefreshToken As String
        <JsonProperty("expires_in")> Public Property ExpiresIn As Integer
        <JsonProperty("created_at")> Public Property CreatedAt As Long
    End Class

    Private Class DeviceCodeResponse
        <JsonProperty("device_code")> Public Property DeviceCode As String
        <JsonProperty("user_code")> Public Property UserCode As String
        <JsonProperty("verification_url")> Public Property VerificationUrl As String
        <JsonProperty("expires_in")> Public Property ExpiresIn As Integer
        <JsonProperty("interval")> Public Property Interval As Integer
    End Class

#End Region 'Nested Types

#Region "Properties"

    ''' <summary>
    ''' The Client ID of the user's own Trakt API app
    ''' </summary>
    Public Shared Property ClientId As String
        Get
            Return AdvancedSettings.GetSetting("ClientID", String.Empty, SettingsSection).Trim
        End Get
        Set(value As String)
            Dim strNew As String = If(value, String.Empty).Trim
            If strNew = ClientId Then Return
            Using settings = New AdvancedSettings()
                settings.SetSetting("ClientID", strNew, SettingsSection)
            End Using
            'tokens belong to the old app
            SaveTokens(New Tokens)
        End Set
    End Property

    Public Shared ReadOnly Property HasClientId As Boolean
        Get
            Return Not String.IsNullOrEmpty(ClientId)
        End Get
    End Property

#End Region 'Properties

#Region "Methods"

    ''' <summary>
    ''' Returns valid tokens: the saved ones, refreshed ones, or (if allowed) new ones after asking the user to sign in.
    ''' Returns Nothing when there is no Client ID or the user cancels.
    ''' </summary>
    Public Shared Function GetTokens(ByVal bAllowSignIn As Boolean) As Tokens
        SyncLock _lock
            If Not HasClientId Then
                If Not bAllowSignIn OrElse _bDeclined Then Return Nothing
                ShowAccountDialog()
                If LoadTokens().IsValid Then Return LoadTokens()
                _bDeclined = True
                Return Nothing
            End If

            Dim tTokens As Tokens = LoadTokens()
            If tTokens.IsValid AndAlso Not tTokens.IsExpired Then Return tTokens

            If Not String.IsNullOrEmpty(tTokens.RefreshToken) Then
                Dim tRefreshed As Tokens = Refresh(tTokens.RefreshToken)
                If tRefreshed IsNot Nothing Then
                    SaveTokens(tRefreshed)
                    Return tRefreshed
                End If
            End If

            If Not bAllowSignIn OrElse _bDeclined Then Return Nothing
            ShowAccountDialog()
            tTokens = LoadTokens()
            If tTokens.IsValid Then Return tTokens
            _bDeclined = True
            Return Nothing
        End SyncLock
    End Function

    ''' <summary>
    ''' Forces a refresh of the saved tokens (e.g. after the API answered 401). Returns Nothing if that is not possible.
    ''' </summary>
    Public Shared Function ForceRefresh() As Tokens
        SyncLock _lock
            Dim tTokens As Tokens = LoadTokens()
            If String.IsNullOrEmpty(tTokens.RefreshToken) OrElse Not HasClientId Then Return Nothing
            Dim tRefreshed As Tokens = Refresh(tTokens.RefreshToken)
            If tRefreshed IsNot Nothing Then SaveTokens(tRefreshed)
            Return tRefreshed
        End SyncLock
    End Function

    Public Shared Function LoadTokens() As Tokens
        Dim tTokens As New Tokens
        tTokens.AccessToken = AdvancedSettings.GetSetting("AccessToken", String.Empty, SettingsSection)
        tTokens.RefreshToken = AdvancedSettings.GetSetting("RefreshToken", String.Empty, SettingsSection)
        Integer.TryParse(AdvancedSettings.GetSetting("ExpiresInSeconds", "0", SettingsSection), tTokens.ExpiresInSeconds)
        Dim lCreated As Long
        If Long.TryParse(AdvancedSettings.GetSetting("CreatedAt", "0", SettingsSection), lCreated) AndAlso lCreated > 0 Then
            tTokens.CreatedAt = FromUnix(lCreated)
        End If
        Return tTokens
    End Function

    Private Shared Sub SaveTokens(ByVal tTokens As Tokens)
        Using settings = New AdvancedSettings()
            settings.SetSetting("AccessToken", tTokens.AccessToken, SettingsSection)
            settings.SetSetting("RefreshToken", tTokens.RefreshToken, SettingsSection)
            settings.SetSetting("ExpiresInSeconds", tTokens.ExpiresInSeconds.ToString, SettingsSection)
            settings.SetSetting("CreatedAt", If(tTokens.CreatedAt = Date.MinValue, "0", ToUnix(tTokens.CreatedAt).ToString), SettingsSection)
        End Using
    End Sub

    Public Shared Sub SignOut()
        SyncLock _lock
            SaveTokens(New Tokens)
        End SyncLock
    End Sub

    Private Shared Function FromUnix(ByVal lSeconds As Long) As Date
        Return New Date(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(lSeconds)
    End Function

    Private Shared Function ToUnix(ByVal dDate As Date) As Long
        Return CLng((dDate.ToUniversalTime - New Date(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds)
    End Function

    Private Shared Function ToTokens(ByVal tResponse As TokenResponse) As Tokens
        If tResponse Is Nothing OrElse String.IsNullOrEmpty(tResponse.AccessToken) Then Return Nothing
        Return New Tokens With {
            .AccessToken = tResponse.AccessToken,
            .RefreshToken = If(tResponse.RefreshToken, String.Empty),
            .ExpiresInSeconds = If(tResponse.ExpiresIn > 0, tResponse.ExpiresIn, 7 * 24 * 3600),
            .CreatedAt = If(tResponse.CreatedAt > 0, FromUnix(tResponse.CreatedAt), Date.UtcNow)}
    End Function

    Private Shared Function Post(ByVal strPath As String, ByVal oBody As Object, ByRef iStatus As Integer) As String
        Net.ServicePointManager.SecurityProtocol = Net.ServicePointManager.SecurityProtocol Or Net.SecurityProtocolType.Tls12
        Using client As New HttpClient()
            client.Timeout = TimeSpan.FromSeconds(30)
            client.DefaultRequestHeaders.UserAgent.ParseAdd(String.Concat("EmberMediaManager/", Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString))
            Using content As New StringContent(JsonConvert.SerializeObject(oBody), Encoding.UTF8, "application/json")
                Using response = client.PostAsync(String.Concat(AuthBaseUrl, strPath), content).Result
                    iStatus = CInt(response.StatusCode)
                    Return response.Content.ReadAsStringAsync().Result
                End Using
            End Using
        End Using
    End Function

    Private Shared Function Refresh(ByVal strRefreshToken As String) As Tokens
        Try
            Dim iStatus As Integer
            Dim strResult As String = Post("/oauth/token", New Dictionary(Of String, String) From {
                                           {"refresh_token", strRefreshToken},
                                           {"client_id", ClientId},
                                           {"redirect_uri", OobRedirect},
                                           {"grant_type", "refresh_token"}}, iStatus)
            If iStatus = 200 Then
                logger.Info("[TraktAuth] [Refresh] new access token received")
                Return ToTokens(JsonConvert.DeserializeObject(Of TokenResponse)(strResult))
            End If
            logger.Warn(String.Format("[TraktAuth] [Refresh] failed, HTTP {0}: {1}", iStatus, strResult))
        Catch ex As Exception
            logger.Error(ex, "[TraktAuth] [Refresh]")
        End Try
        Return Nothing
    End Function

    ''' <summary>
    ''' Shows the Trakt account dialog (Client ID with instructions, sign-in). Runs on its own STA thread so it works
    ''' from background threads too.
    ''' </summary>
    Public Shared Function ShowAccountDialog() As DialogResult
        _bDeclined = False
        Dim nResult As DialogResult = DialogResult.Cancel
        Dim tThread As New Thread(Sub()
                                      Using dlg As New dlgTraktAccount
                                          nResult = dlg.ShowDialog()
                                      End Using
                                  End Sub)
        tThread.SetApartmentState(ApartmentState.STA)
        tThread.Start()
        tThread.Join()
        Return nResult
    End Function

#End Region 'Methods

#Region "Dialog"

    ''' <summary>
    ''' Dialog to enter the Client ID (with step-by-step instructions) and to sign in with a code on trakt.tv
    ''' </summary>
    Private Class dlgTraktAccount
        Inherits Form

        Private ReadOnly txtClientId As New TextBox
        Private ReadOnly lblStatus As New Label
        Private ReadOnly lblCodeTitle As New Label
        Private ReadOnly rowCode As UserActionUI.CopyRow
        Private ReadOnly lblActivate As New Label
        Private ReadOnly rowActivate As UserActionUI.LinkRow
        Private ReadOnly btnSignIn As New Button
        Private ReadOnly btnSignOut As New Button
        Private ReadOnly btnClose As New Button
        Private _cts As CancellationTokenSource

        Public Sub New()
            Text = "Trakt account"
            FormBorderStyle = FormBorderStyle.FixedDialog
            MaximizeBox = False
            MinimizeBox = False
            StartPosition = FormStartPosition.CenterScreen
            TopMost = True
            Font = New Font("Segoe UI", 9.0!)
            AutoScaleMode = AutoScaleMode.Dpi
            ClientSize = New Size(600, 700)

            Dim pnl As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .Padding = New Padding(12), .AutoScroll = True}

            pnl.Controls.Add(NewText("Trakt needs your own free Trakt API app. You only do this once.", True, 0))

            pnl.Controls.Add(NewText("1. Sign in to trakt.tv in your web browser (create a free account if you have none).", False, 8))

            pnl.Controls.Add(NewText("2. Open this page (click Open, or click Copy and paste the address into your browser). Trakt asks you once to connect a GitHub account, because only verified developers can create apps. A free GitHub account is enough.", False, 8))
            pnl.Controls.Add(UserActionUI.CreateLinkRow(NewAppUrl, 380))
            pnl.Controls.Add(NewText("Already created an app? Your apps are here:", False, 2))
            pnl.Controls.Add(UserActionUI.CreateLinkRow(AppsUrl, 380))

            pnl.Controls.Add(NewText("3. Create a new app with these values (click Copy, then paste them into the Trakt page):", False, 8))
            Dim tblValues As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .Margin = New Padding(12, 0, 3, 0)}
            AddValueRow(tblValues, "Name:", "Ember Media Manager")
            AddValueRow(tblValues, "Description:", "My personal Ember Media Manager")
            AddValueRow(tblValues, "Redirect URI (if it asks):", OobRedirect)
            pnl.Controls.Add(tblValues)
            pnl.Controls.Add(NewText("Leave everything else as it is and save. Your app stays a private ""Development"" app. That's all you need, because only you sign in to it.", False, 2))

            pnl.Controls.Add(NewText("4. Copy the Client ID shown on the app's page (a long string of letters and numbers) and click Paste. You don't need the Client Secret.", False, 8))
            Dim pnlClientId As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .WrapContents = False, .Margin = New Padding(3)}
            Dim lblClientId As New Label With {.AutoSize = True, .Text = "Client ID:", .Margin = New Padding(0, 6, 3, 0)}
            txtClientId.Width = 390
            txtClientId.Text = ClientId
            Dim btnPaste As Button = UserActionUI.CreatePasteButton(txtClientId)
            btnPaste.Margin = New Padding(3, 0, 0, 0)
            pnlClientId.Controls.AddRange(New Control() {lblClientId, txtClientId, btnPaste})
            pnl.Controls.Add(pnlClientId)

            pnl.Controls.Add(NewText("5. Click Sign in. Ember shows a code and opens the Trakt page where you enter it.", False, 8))
            Dim pnlButtons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.LeftToRight, .Margin = New Padding(0, 3, 0, 0)}
            btnSignIn.Text = "Sign in"
            btnSignIn.AutoSize = True
            AddHandler btnSignIn.Click, AddressOf SignIn_Click
            btnSignOut.Text = "Sign out"
            btnSignOut.AutoSize = True
            AddHandler btnSignOut.Click, Sub()
                                             SignOut()
                                             UpdateStatus()
                                         End Sub
            btnClose.Text = "Close"
            btnClose.AutoSize = True
            btnClose.DialogResult = DialogResult.Cancel
            pnlButtons.Controls.AddRange({btnSignIn, btnSignOut, btnClose})
            pnl.Controls.Add(pnlButtons)

            lblCodeTitle.AutoSize = True
            lblCodeTitle.Text = "Your code (already copied for you, just paste it on the Trakt page):"
            lblCodeTitle.Margin = New Padding(3, 8, 3, 0)
            lblCodeTitle.Visible = False
            pnl.Controls.Add(lblCodeTitle)
            rowCode = UserActionUI.CreateCopyRow(String.Empty, 220, New Font("Consolas", 18.0!, FontStyle.Bold))
            rowCode.Visible = False
            pnl.Controls.Add(rowCode)
            lblActivate.AutoSize = True
            lblActivate.Text = "Enter the code on this page (it should have opened already):"
            lblActivate.Visible = False
            pnl.Controls.Add(lblActivate)
            rowActivate = UserActionUI.CreateLinkRow(String.Empty, 380)
            rowActivate.Visible = False
            pnl.Controls.Add(rowActivate)

            lblStatus.AutoSize = True
            lblStatus.MaximumSize = New Size(560, 0)
            lblStatus.Margin = New Padding(3, 8, 3, 3)
            pnl.Controls.Add(lblStatus)

            Controls.Add(pnl)
            CancelButton = btnClose
            UpdateStatus()
        End Sub

        Private Shared Function NewText(ByVal strText As String, ByVal bBold As Boolean, ByVal iTopMargin As Integer) As Label
            Dim lblNew As New Label With {.AutoSize = True, .MaximumSize = New Size(560, 0), .Margin = New Padding(3, iTopMargin, 3, 2), .Text = strText}
            If bBold Then lblNew.Font = New Font("Segoe UI", 9.0!, FontStyle.Bold)
            Return lblNew
        End Function

        Private Shared Sub AddValueRow(ByVal tblTarget As TableLayoutPanel, ByVal strLabel As String, ByVal strValue As String)
            tblTarget.Controls.Add(New Label With {.AutoSize = True, .Text = strLabel, .Anchor = AnchorStyles.Left})
            tblTarget.Controls.Add(UserActionUI.CreateCopyRow(strValue, 240))
        End Sub

        Private Sub ShowCode(ByVal bVisible As Boolean)
            lblCodeTitle.Visible = bVisible
            rowCode.Visible = bVisible
            lblActivate.Visible = bVisible
            rowActivate.Visible = bVisible
        End Sub

        Private Sub UpdateStatus()
            Dim tTokens As Tokens = LoadTokens()
            If Not HasClientId Then
                lblStatus.Text = "Not set up yet: follow the steps above."
            ElseIf tTokens.IsValid Then
                lblStatus.Text = "Signed in. Ember will keep you signed in."
            Else
                lblStatus.Text = "Client ID saved. Click Sign in."
            End If
            btnSignOut.Enabled = tTokens.IsValid
        End Sub

        Private Async Sub SignIn_Click(sender As Object, e As EventArgs)
            Dim strClientId As String = txtClientId.Text.Trim
            If String.IsNullOrEmpty(strClientId) OrElse strClientId.Contains(" ") Then
                lblStatus.Text = "Please paste the Client ID of your Trakt app first (see the steps above)."
                Return
            End If
            ClientId = strClientId

            btnSignIn.Enabled = False
            txtClientId.Enabled = False
            _cts = New CancellationTokenSource
            Try
                Dim iStatus As Integer
                Dim strResult As String = Await Tasks.Task.Run(Function() Post("/oauth/device/code", New Dictionary(Of String, String) From {{"client_id", strClientId}}, iStatus))
                If iStatus = 401 OrElse iStatus = 404 Then
                    lblStatus.Text = "Trakt doesn't know this Client ID. Please check that you copied the Client ID (not the Client Secret) completely."
                    Return
                ElseIf iStatus <> 200 Then
                    lblStatus.Text = String.Format("Trakt answered with error {0}. Please try again later.", iStatus)
                    logger.Warn(String.Format("[TraktAuth] [DeviceCode] HTTP {0}: {1}", iStatus, strResult))
                    Return
                End If

                Dim tCode = JsonConvert.DeserializeObject(Of DeviceCodeResponse)(strResult)
                rowCode.Value = tCode.UserCode
                rowActivate.Url = tCode.VerificationUrl
                ShowCode(True)
                lblStatus.Text = "Waiting for you to enter the code on trakt.tv and allow access..."
                UserActionUI.CopyText(tCode.UserCode)
                UserActionUI.OpenUrl(tCode.VerificationUrl)

                Dim iInterval As Integer = Math.Max(tCode.Interval, 5)
                Dim dEnd As Date = Date.UtcNow.AddSeconds(tCode.ExpiresIn)
                While Date.UtcNow < dEnd
                    Await Tasks.Task.Delay(iInterval * 1000, _cts.Token)
                    strResult = Await Tasks.Task.Run(Function() Post("/oauth/device/token", New Dictionary(Of String, String) From {{"code", tCode.DeviceCode}, {"client_id", strClientId}}, iStatus))
                    Select Case iStatus
                        Case 200
                            Dim tTokens As Tokens = ToTokens(JsonConvert.DeserializeObject(Of TokenResponse)(strResult))
                            If tTokens IsNot Nothing Then
                                SaveTokens(tTokens)
                                ShowCode(False)
                                UpdateStatus()
                                DialogResult = DialogResult.OK
                                Return
                            End If
                        Case 400 'pending
                        Case 429 'slow down
                            iInterval += 5
                        Case 418
                            lblStatus.Text = "You denied access on trakt.tv. Click Sign in to try again."
                            Exit While
                        Case 409
                            lblStatus.Text = "This code was already used. Click Sign in to get a new one."
                            Exit While
                        Case Else 'expired or invalid
                            lblStatus.Text = "The code has expired. Click Sign in to get a new one."
                            Exit While
                    End Select
                End While
                ShowCode(False)
                If Date.UtcNow >= dEnd Then lblStatus.Text = "The code has expired. Click Sign in to get a new one."
            Catch ex As OperationCanceledException
            Catch ex As Exception
                logger.Error(ex, "[TraktAuth] [SignIn]")
                lblStatus.Text = String.Concat("Sign-in failed: ", ex.Message)
            Finally
                If Not IsDisposed Then
                    btnSignIn.Enabled = True
                    txtClientId.Enabled = True
                End If
            End Try
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            If _cts IsNot Nothing Then _cts.Cancel()
            'keep a changed Client ID even when the user closes without signing in
            If Not String.IsNullOrEmpty(txtClientId.Text.Trim) AndAlso Not txtClientId.Text.Trim.Contains(" ") Then
                ClientId = txtClientId.Text.Trim
            End If
            MyBase.OnFormClosing(e)
        End Sub
    End Class

#End Region 'Dialog

End Class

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

Imports EmberAPI

Public Class frmSettingsHolder

#Region "Events"

    Public Event ModuleSettingsChanged()

    Public Event SetupScraperChanged(ByVal state As Boolean, ByVal difforder As Integer)

    Public Event SetupNeedsRestart()

#End Region 'Events

#Region "Fields"

    Friend txtPin As New TextBox
    Private lblPin As New Label
    Private WithEvents btnTestKey As New Button

#End Region 'Fields

#Region "Properties"

#End Region 'Properties

#Region "Methods"

    Public Sub New()
        InitializeComponent()
        SetUp()
        SetUpApiKey()
    End Sub

    'TheTVDB API v4 needs the user's own key (+ maybe a PIN): show key and PIN fields with step-by-step help
    Private Sub SetUpApiKey()
        For Each cControl As Control In New Control() {lblApiKey, txtApiKey, btnUnlockAPI, lblEMMAPI, pbApiKeyInfo, chkFallBackEng}
            tblScraperOpts.Controls.Remove(cControl)
        Next
        btnUnlockAPI.Visible = False
        lblEMMAPI.Visible = False
        txtApiKey.Enabled = True

        Dim fntRegular As New Font("Segoe UI", 8.25!, FontStyle.Regular)

        lblApiKey.Text = "API Key (required):"
        lblPin.Text = "PIN (only if needed):"
        lblPin.AutoSize = True
        lblPin.Anchor = AnchorStyles.Left
        lblPin.Font = fntRegular
        txtPin.Size = txtApiKey.Size
        txtPin.Anchor = AnchorStyles.Left
        txtPin.Font = fntRegular
        AddHandler txtPin.TextChanged, AddressOf SettingsChanged
        btnTestKey.Text = "Test key"
        btnTestKey.AutoSize = True
        btnTestKey.Anchor = AnchorStyles.Left
        btnTestKey.Font = fntRegular
        btnTestKey.UseVisualStyleBackColor = True

        'every web address can be opened AND copied, key and PIN can be pasted with one click
        Dim btnPasteKey As Button = UserActionUI.CreatePasteButton(txtApiKey, fntRegular)
        Dim btnPastePin As Button = UserActionUI.CreatePasteButton(txtPin, fntRegular)
        Dim lblStepsSignup As Label = NewHelpLabel(TVDBv4.Client.KeyStepsSignup, fntRegular)
        Dim rowSignup As UserActionUI.LinkRow = UserActionUI.CreateLinkRow(TVDBv4.Client.KeyHelpURL, 250, fntRegular)
        Dim lblStepsKey As Label = NewHelpLabel(TVDBv4.Client.KeyStepsKey, fntRegular)
        Dim rowSubscribe As UserActionUI.LinkRow = UserActionUI.CreateLinkRow(TVDBv4.Client.SubscribeURL, 250, fntRegular)
        Dim lblStepsSave As Label = NewHelpLabel(TVDBv4.Client.KeyStepsSave, fntRegular)

        tblScraperOpts.SuspendLayout()
        tblScraperOpts.RowStyles.Clear()
        tblScraperOpts.RowCount = 8
        For i As Integer = 0 To 7
            tblScraperOpts.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        tblScraperOpts.Controls.Add(lblApiKey, 0, 0)
        tblScraperOpts.Controls.Add(txtApiKey, 1, 0)
        tblScraperOpts.Controls.Add(btnPasteKey, 2, 0)
        tblScraperOpts.Controls.Add(pbApiKeyInfo, 3, 0)
        tblScraperOpts.Controls.Add(lblPin, 0, 1)
        tblScraperOpts.Controls.Add(txtPin, 1, 1)
        tblScraperOpts.Controls.Add(btnPastePin, 2, 1)
        tblScraperOpts.Controls.Add(btnTestKey, 3, 1)
        tblScraperOpts.Controls.Add(chkFallBackEng, 0, 2)
        tblScraperOpts.SetColumnSpan(chkFallBackEng, 4)
        Dim iRow As Integer = 3
        For Each cHelp As Control In New Control() {lblStepsSignup, rowSignup, lblStepsKey, rowSubscribe, lblStepsSave}
            tblScraperOpts.Controls.Add(cHelp, 0, iRow)
            tblScraperOpts.SetColumnSpan(cHelp, 4)
            iRow += 1
        Next
        tblScraperOpts.ResumeLayout(True)
    End Sub

    Private Shared Function NewHelpLabel(ByVal strText As String, ByVal fntFont As Font) As Label
        Return New Label With {
            .AutoSize = True,
            .MaximumSize = New Size(410, 0),
            .Font = fntFont,
            .Text = strText,
            .Margin = New Padding(3, 6, 3, 0)
        }
    End Function

    Private Sub btnTestKey_Click(sender As Object, e As EventArgs) Handles btnTestKey.Click
        If String.IsNullOrEmpty(txtApiKey.Text.Trim) Then
            MessageBox.Show(String.Concat("Please enter your TheTVDB API key first.", Environment.NewLine, Environment.NewLine, TVDBv4.Client.KeyHelpText),
                            "TVDB", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim strResult As String
        Cursor = Cursors.WaitCursor
        Try
            strResult = New TVDBv4.Client(txtApiKey.Text, txtPin.Text).TestLogin()
        Finally
            Cursor = Cursors.Default
        End Try
        If String.IsNullOrEmpty(strResult) Then
            MessageBox.Show("The key works. Click OK or Apply in the settings window to save it.", "TVDB", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Else
            MessageBox.Show(String.Concat(strResult, Environment.NewLine, Environment.NewLine, TVDBv4.Client.KeyHelpText),
                            "TVDB", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    Private Sub pbApiKeyInfo_Click(sender As Object, e As EventArgs) Handles pbApiKeyInfo.Click
        Functions.Launch(My.Resources.urlAPIKey)
    End Sub

    Private Sub btnDown_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnDown.Click
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Data._AssemblyName).ModuleOrder
        If order < ModulesManager.Instance.externalScrapersModules_Data_TV.Count - 1 Then
            ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.ModuleOrder = order + 1).ModuleOrder = order
            ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Data._AssemblyName).ModuleOrder = order + 1
            RaiseEvent SetupScraperChanged(chkEnabled.Checked, 1)
            orderChanged()
        End If
    End Sub

    Private Sub btnUp_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnUp.Click
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Data._AssemblyName).ModuleOrder
        If order > 0 Then
            ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.ModuleOrder = order - 1).ModuleOrder = order
            ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Data._AssemblyName).ModuleOrder = order - 1
            RaiseEvent SetupScraperChanged(chkEnabled.Checked, -1)
            orderChanged()
        End If
    End Sub

    Private Sub btnUnlockAPI_Click(sender As Object, e As EventArgs) Handles btnUnlockAPI.Click
        If btnUnlockAPI.Text = Master.eLang.GetString(1188, "Use my own API key") Then
            btnUnlockAPI.Text = Master.eLang.GetString(443, "Use embedded API Key")
            lblEMMAPI.Visible = False
            txtApiKey.Enabled = True
        Else
            btnUnlockAPI.Text = Master.eLang.GetString(1188, "Use my own API key")
            chkScraperShowEpisodeGuide.Checked = False
            lblEMMAPI.Visible = True
            txtApiKey.Enabled = False
            txtApiKey.Text = String.Empty
        End If
    End Sub

    Private Sub cbEnabled_CheckedChanged(ByVal sender As Object, ByVal e As EventArgs) Handles chkEnabled.CheckedChanged
        RaiseEvent SetupScraperChanged(chkEnabled.Checked, 0)
    End Sub

    Private Sub chkScraperShowEpisodeGuide_CheckedChanged(ByVal sender As Object, ByVal e As EventArgs) Handles chkScraperShowEpisodeGuide.CheckedChanged
        If String.IsNullOrEmpty(txtApiKey.Text) AndAlso chkScraperShowEpisodeGuide.Checked Then
            MessageBox.Show(Master.eLang.GetString(1133, "You need your own API key for that"), Master.eLang.GetString(1134, "Error"), MessageBoxButtons.OK, MessageBoxIcon.Information)
            chkScraperShowEpisodeGuide.Checked = False
        End If
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub txtTMDBApiKey_TextChanged(ByVal sender As Object, ByVal e As EventArgs) Handles txtApiKey.TextChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub SettingsChanged(ByVal sender As Object, ByVal e As EventArgs) Handles _
        chkFallBackEng.CheckedChanged,
        chkScraperEpisodeActors.CheckedChanged,
        chkScraperEpisodeAired.CheckedChanged,
        chkScraperEpisodeCredits.CheckedChanged,
        chkScraperEpisodeDirectors.CheckedChanged,
        chkScraperEpisodeGuestStars.CheckedChanged,
        chkScraperEpisodePlot.CheckedChanged,
        chkScraperEpisodeRating.CheckedChanged,
        chkScraperEpisodeTitle.CheckedChanged,
        chkScraperShowActors.CheckedChanged,
        chkScraperShowGenres.CheckedChanged,
        chkScraperShowMPAA.CheckedChanged,
        chkScraperShowPlot.CheckedChanged,
        chkScraperShowPremiered.CheckedChanged,
        chkScraperShowRating.CheckedChanged,
        chkScraperShowRuntime.CheckedChanged,
        chkScraperShowStatus.CheckedChanged,
        chkScraperShowStudios.CheckedChanged,
        chkScraperShowTitle.CheckedChanged

        RaiseEvent ModuleSettingsChanged()
    End Sub

    Sub orderChanged()
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Data_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Data._AssemblyName).ModuleOrder
        If ModulesManager.Instance.externalScrapersModules_Data_TV.Count > 1 Then
            btnDown.Enabled = (order < ModulesManager.Instance.externalScrapersModules_Data_TV.Count - 1)
            btnUp.Enabled = (order > 0)
        Else
            btnDown.Enabled = False
            btnUp.Enabled = False
        End If
    End Sub

    Private Sub SetUp()
        btnUnlockAPI.Text = Master.eLang.GetString(1188, "Use my own API key")
        chkEnabled.Text = Master.eLang.GetString(774, "Enabled")
        chkFallBackEng.Text = Master.eLang.GetString(922, "Fallback to english")
        chkScraperEpisodeActors.Text = Master.eLang.GetString(231, "Actors")
        chkScraperEpisodeAired.Text = Master.eLang.GetString(728, "Aired")
        chkScraperEpisodeCredits.Text = Master.eLang.GetString(394, "Credits (Writers)")
        chkScraperEpisodeDirectors.Text = Master.eLang.GetString(940, "Directors")
        chkScraperEpisodeGuestStars.Text = Master.eLang.GetString(508, "Guest Stars")
        chkScraperEpisodePlot.Text = Master.eLang.GetString(65, "Plot")
        chkScraperEpisodeRating.Text = Master.eLang.GetString(400, "Rating")
        chkScraperEpisodeTitle.Text = Master.eLang.GetString(21, "Title")
        chkScraperShowActors.Text = Master.eLang.GetString(231, "Actors")
        chkScraperShowEpisodeGuide.Text = Master.eLang.GetString(723, "Episode Guide URL")
        chkScraperShowGenres.Text = Master.eLang.GetString(725, "Genres")
        chkScraperShowMPAA.Text = Master.eLang.GetString(401, "MPAA")
        chkScraperShowPlot.Text = Master.eLang.GetString(65, "Plot")
        chkScraperShowPremiered.Text = Master.eLang.GetString(724, "Premiered")
        chkScraperShowRating.Text = Master.eLang.GetString(400, "Rating")
        chkScraperShowRuntime.Text = Master.eLang.GetString(238, "Runtime")
        chkScraperShowStatus.Text = Master.eLang.GetString(215, "Status")
        chkScraperShowStudios.Text = Master.eLang.GetString(226, "Studios")
        chkScraperShowTitle.Text = Master.eLang.GetString(21, "Title")
        gbScraperFieldsOpts.Text = Master.eLang.GetString(791, "Scraper Fields - Scraper specific")
        gbScraperOpts.Text = Master.eLang.GetString(1186, "Scraper Options")
        lblApiKey.Text = "API Key (required):"
        lblEMMAPI.Text = Master.eLang.GetString(1189, "Ember Media Manager Embedded API Key")
        lblInfoBottom.Text = String.Format(Master.eLang.GetString(790, "These settings are specific to this module.{0}Please refer to the global settings for more options."), Environment.NewLine)
        lblScraperOrder.Text = Master.eLang.GetString(168, "Scrape Order")
    End Sub

#End Region 'Methods

End Class
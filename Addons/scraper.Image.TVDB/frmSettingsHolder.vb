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

Imports System.IO
Imports EmberAPI
Imports System.Diagnostics

Public Class frmSettingsHolder

#Region "Events"

    Public Event ModuleSettingsChanged()

    Public Event SetupScraperChanged(ByVal state As Boolean, ByVal difforder As Integer)

    Public Event SetupNeedsRestart()

#End Region 'Events

#Region "Fields"

#End Region 'Fields

#Region "Properties"

#End Region 'Properties

#Region "Methods"

    Public Sub New()
        InitializeComponent()
        Me.SetUp()
        SetUpApiKey()
    End Sub

    'TheTVDB API v4: the image scraper uses the key and PIN from the TVDB data scraper settings
    Private Sub SetUpApiKey()
        For Each cControl As Control In New Control() {lblAPIKey, txtApiKey, btnUnlockAPI, lblEMMAPI, pbApiKeyInfo}
            tblScraperOpts.Controls.Remove(cControl)
            cControl.Visible = False
        Next
        Dim lblNote As New Label With {
            .AutoSize = True,
            .MaximumSize = New Size(410, 0),
            .Font = New Font("Segoe UI", 8.25!, FontStyle.Regular),
            .Text = String.Concat("This scraper needs your own free TheTVDB API key.", Environment.NewLine,
                                  "It uses the API key and PIN you enter under Settings > TV Shows > Scrapers - Data > TVDB, where the steps to get a key are shown.")
        }
        Dim lnkHelp As New LinkLabel With {
            .AutoSize = True,
            .Font = New Font("Segoe UI", 8.25!, FontStyle.Regular),
            .Text = TVDBv4.Client.KeyHelpURL
        }
        AddHandler lnkHelp.LinkClicked, Sub(sender As Object, e As LinkLabelLinkClickedEventArgs) Functions.Launch(TVDBv4.Client.KeyHelpURL)
        tblScraperOpts.Controls.Add(lblNote, 0, 0)
        tblScraperOpts.SetColumnSpan(lblNote, 4)
        tblScraperOpts.Controls.Add(lnkHelp, 0, 1)
        tblScraperOpts.SetColumnSpan(lnkHelp, 4)
        tblScraperOpts.RowStyles(0) = New RowStyle(SizeType.AutoSize)
    End Sub

    Private Sub btnDown_Click(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles btnDown.Click
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Image._AssemblyName).ModuleOrder
        If order < ModulesManager.Instance.externalScrapersModules_Image_TV.Count - 1 Then
            ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.ModuleOrder = order + 1).ModuleOrder = order
            ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Image._AssemblyName).ModuleOrder = order + 1
            RaiseEvent SetupScraperChanged(chkEnabled.Checked, 1)
            orderChanged()
        End If
    End Sub

    Private Sub btnUp_Click(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles btnUp.Click
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Image._AssemblyName).ModuleOrder
        If order > 0 Then
            ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.ModuleOrder = order - 1).ModuleOrder = order
            ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Image._AssemblyName).ModuleOrder = order - 1
            RaiseEvent SetupScraperChanged(chkEnabled.Checked, -1)
            orderChanged()
        End If
    End Sub

    Private Sub btnUnlockAPI_Click(sender As Object, e As EventArgs) Handles btnUnlockAPI.Click
        If Me.btnUnlockAPI.Text = Master.eLang.GetString(1188, "Use my own API key") Then
            Me.btnUnlockAPI.Text = Master.eLang.GetString(443, "Use embedded API Key")
            Me.lblEMMAPI.Visible = False
            Me.txtApiKey.Enabled = True
        Else
            Me.btnUnlockAPI.Text = Master.eLang.GetString(1188, "Use my own API key")
            Me.lblEMMAPI.Visible = True
            Me.txtApiKey.Enabled = False
            Me.txtApiKey.Text = String.Empty
        End If
    End Sub

    Private Sub cbEnabled_CheckedChanged(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles chkEnabled.CheckedChanged
        RaiseEvent SetupScraperChanged(chkEnabled.Checked, 0)
    End Sub

    Private Sub chkScrapeSeasonBanner_CheckedChanged(sender As Object, e As EventArgs) Handles chkScrapeSeasonBanner.CheckedChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub chkScrapeShowBanner_CheckedChanged(sender As Object, e As EventArgs) Handles chkScrapeShowBanner.CheckedChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub chkScrapeShowFanart_CheckedChanged(sender As Object, e As EventArgs) Handles chkScrapeShowFanart.CheckedChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub chkScrapeSeasonPoster_CheckedChanged(sender As Object, e As EventArgs) Handles chkScrapeSeasonPoster.CheckedChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub chkScrapeShowPoster_CheckedChanged(sender As Object, e As EventArgs) Handles chkScrapeShowPoster.CheckedChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Sub orderChanged()
        Dim order As Integer = ModulesManager.Instance.externalScrapersModules_Image_TV.FirstOrDefault(Function(p) p.AssemblyName = TVDB_Image._AssemblyName).ModuleOrder
        If ModulesManager.Instance.externalScrapersModules_Image_TV.Count > 1 Then
            btnDown.Enabled = (order < ModulesManager.Instance.externalScrapersModules_Image_TV.Count - 1)
            btnUp.Enabled = (order > 0)
        Else
            btnDown.Enabled = False
            btnUp.Enabled = False
        End If
    End Sub

    Sub SetUp()
        Me.btnUnlockAPI.Text = Master.eLang.GetString(1188, "Use my own API key")
        Me.chkEnabled.Text = Master.eLang.GetString(774, "Enabled")
        Me.chkScrapeEpisodePoster.Text = Master.eLang.GetString(148, "Poster")
        Me.chkScrapeSeasonBanner.Text = Master.eLang.GetString(838, "Banner")
        Me.chkScrapeSeasonPoster.Text = Master.eLang.GetString(148, "Poster")
        Me.chkScrapeShowBanner.Text = Master.eLang.GetString(838, "Banner")
        Me.chkScrapeShowFanart.Text = Master.eLang.GetString(149, "Fanart")
        Me.chkScrapeShowPoster.Text = Master.eLang.GetString(148, "Poster")
        Me.gbScraperImagesOpts.Text = Master.eLang.GetString(268, "Images - Scraper specific")
        Me.gbScraperImagesEpisode.Text = Master.eLang.GetString(727, "Episode")
        Me.gbScraperImagesSeason.Text = Master.eLang.GetString(650, "Season")
        Me.gbScraperImagesTVShow.Text = Master.eLang.GetString(700, "TV Show")
        Me.gbScraperOpts.Text = Master.eLang.GetString(1186, "Scraper Options")
        Me.lblAPIKey.Text = String.Concat(Master.eLang.GetString(932, "TVDB API Key"), ":")
        Me.lblEMMAPI.Text = Master.eLang.GetString(1189, "Ember Media Manager Embedded API Key")
        Me.lblInfoBottom.Text = String.Format(Master.eLang.GetString(790, "These settings are specific to this module.{0}Please refer to the global settings for more options."), Environment.NewLine)
        Me.lblScraperOrder.Text = Master.eLang.GetString(168, "Scrape Order")
    End Sub

    Private Sub txtApiKey_TextChanged(ByVal sender As System.Object, ByVal e As System.EventArgs) Handles txtApiKey.TextChanged
        RaiseEvent ModuleSettingsChanged()
    End Sub

    Private Sub pbApiKeyInfo_Click(sender As System.Object, e As System.EventArgs) Handles pbApiKeyInfo.Click
        Functions.Launch(My.Resources.urlAPIKey)
    End Sub

#End Region 'Methods

End Class
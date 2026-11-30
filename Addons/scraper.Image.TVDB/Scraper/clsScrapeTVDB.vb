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
Imports NLog
Imports Newtonsoft.Json.Linq
Imports ScraperModule.TVDBv4

Namespace TVDBs

    ''' <summary>
    ''' TV image scraper for TheTVDB API v4. Uses the API key and PIN from the TVDB data scraper settings.
    ''' </summary>
    Public Class Scraper

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        'TheTVDB v4 artwork types (see /artwork/types)
        Private Const ArtworkSeriesBanner As Integer = 1
        Private Const ArtworkSeriesPoster As Integer = 2
        Private Const ArtworkSeriesBackground As Integer = 3
        Private Const ArtworkSeasonBanner As Integer = 6
        Private Const ArtworkSeasonPoster As Integer = 7

        Friend WithEvents bwTVDB As New ComponentModel.BackgroundWorker

        Private _Client As Client

#End Region 'Fields

#Region "Methods"

        Public Sub New(ByVal SpecialSettings As TVDB_Image.SpecialSettings)
            _Client = New Client(SpecialSettings.ApiKey, SpecialSettings.PIN)
        End Sub

        Public ReadOnly Property HasApiKey As Boolean
            Get
                Return _Client.HasApiKey
            End Get
        End Property

        ''' <summary>
        ''' Gets the show, season and episode images in the content language, in English and without language
        ''' </summary>
        Public Function GetAllImages_TV(ByVal tvdbId As Integer, ByVal filteredModifiers As Structures.ScrapeModifiers, ByVal language As String) As MediaContainers.SearchResultsContainer
            Dim alImagesContainer As New MediaContainers.SearchResultsContainer
            Try
                Dim strLanguage As String = Client.ToTVDBLanguage(language)

                'EpisodePoster
                If filteredModifiers.EpisodePoster Then
                    For Each jEpisode As JToken In _Client.GetEpisodes(tvdbId, "official", String.Empty)
                        Dim img As MediaContainers.Image = GetEpisodeImage(jEpisode, Client.GetInt(jEpisode("seasonNumber")), Client.GetInt(jEpisode("number")))
                        If img IsNot Nothing Then alImagesContainer.EpisodePosters.Add(img)
                    Next
                End If

                If Not (filteredModifiers.MainBanner OrElse filteredModifiers.MainFanart OrElse filteredModifiers.MainPoster OrElse filteredModifiers.MainKeyart OrElse
                        filteredModifiers.SeasonBanner OrElse filteredModifiers.SeasonPoster) Then
                    Return alImagesContainer
                End If

                Dim jArtworkData As JToken = _Client.GetData(String.Format("/series/{0}/artworks", tvdbId))
                Dim jArtworks As JArray = If(jArtworkData Is Nothing, Nothing, TryCast(jArtworkData("artworks"), JArray))
                If jArtworks Is Nothing Then Return alImagesContainer

                'season IDs -> season numbers (aired order)
                Dim dicSeasons As New Dictionary(Of Integer, Integer)
                Dim jSeries As JToken = _Client.GetData(String.Format("/series/{0}/extended?short=true", tvdbId))
                Dim jSeasons As JArray = If(jSeries Is Nothing, Nothing, TryCast(jSeries("seasons"), JArray))
                If jSeasons IsNot Nothing Then
                    For Each jSeason As JToken In jSeasons
                        Dim iId As Integer = Client.GetInt(jSeason("id"))
                        Dim strType As String = Client.GetString(jSeason.SelectToken("type.type"))
                        If iId > 0 AndAlso (String.IsNullOrEmpty(strType) OrElse strType = "official") AndAlso Not dicSeasons.ContainsKey(iId) Then
                            dicSeasons.Add(iId, Client.GetInt(jSeason("number")))
                        End If
                    Next
                End If

                For Each jArtwork As JToken In jArtworks
                    If bwTVDB.CancellationPending Then Return alImagesContainer

                    'only images in the content language, in English or without language (like the old TVDB scraper)
                    Dim strArtLanguage As String = Client.GetString(jArtwork("language"))
                    If Not String.IsNullOrEmpty(strArtLanguage) AndAlso
                        Not strArtLanguage.Equals(strLanguage, StringComparison.OrdinalIgnoreCase) AndAlso
                        Not strArtLanguage.Equals("eng", StringComparison.OrdinalIgnoreCase) Then Continue For

                    Dim iSeason As Integer = -1
                    Dim iSeasonId As Integer = Client.GetInt(jArtwork("seasonId"))
                    If iSeasonId > 0 AndAlso Not dicSeasons.TryGetValue(iSeasonId, iSeason) Then
                        'season of another (e.g. DVD) order: skip
                        Continue For
                    End If

                    Select Case Client.GetInt(jArtwork("type"))
                        Case ArtworkSeriesBanner
                            If filteredModifiers.MainBanner Then alImagesContainer.MainBanners.Add(CreateImage(jArtwork, -1))
                        Case ArtworkSeriesPoster
                            If filteredModifiers.MainPoster OrElse filteredModifiers.MainKeyart Then alImagesContainer.MainPosters.Add(CreateImage(jArtwork, -1))
                        Case ArtworkSeriesBackground
                            If filteredModifiers.MainFanart Then alImagesContainer.MainFanarts.Add(CreateImage(jArtwork, -1))
                        Case ArtworkSeasonBanner
                            If filteredModifiers.SeasonBanner AndAlso iSeason > -1 Then alImagesContainer.SeasonBanners.Add(CreateImage(jArtwork, iSeason))
                        Case ArtworkSeasonPoster
                            If filteredModifiers.SeasonPoster AndAlso iSeason > -1 Then alImagesContainer.SeasonPosters.Add(CreateImage(jArtwork, iSeason))
                    End Select
                Next
            Catch ex As Exception
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try

            Return alImagesContainer
        End Function

        Public Function GetImages_TVEpisode(ByVal tvdbId As Integer, ByVal iSeason As Integer, ByVal iEpisode As Integer, ByVal tEpisodeOrdering As Enums.EpisodeOrdering, ByVal filteredModifiers As Structures.ScrapeModifiers) As MediaContainers.SearchResultsContainer
            Dim alImagesContainer As New MediaContainers.SearchResultsContainer
            Try
                If Not filteredModifiers.EpisodePoster Then Return alImagesContainer

                Dim strSeasonType As String = "official"
                Select Case tEpisodeOrdering
                    Case Enums.EpisodeOrdering.Absolute
                        strSeasonType = "absolute"
                    Case Enums.EpisodeOrdering.DVD
                        strSeasonType = "dvd"
                End Select

                Dim lstEpisodes As List(Of JToken) = _Client.GetEpisodes(tvdbId, strSeasonType, String.Empty)
                If lstEpisodes.Count = 0 AndAlso Not strSeasonType = "official" Then
                    'no DVD/absolute order on TheTVDB: use the aired order
                    lstEpisodes = _Client.GetEpisodes(tvdbId, "official", String.Empty)
                End If

                For Each jEpisode As JToken In lstEpisodes
                    Dim bMatch As Boolean
                    If tEpisodeOrdering = Enums.EpisodeOrdering.Absolute Then
                        bMatch = Client.GetInt(jEpisode("number")) = iEpisode OrElse Client.GetInt(jEpisode("absoluteNumber")) = iEpisode
                    Else
                        bMatch = Client.GetInt(jEpisode("seasonNumber")) = iSeason AndAlso Client.GetInt(jEpisode("number")) = iEpisode
                    End If
                    If bMatch Then
                        Dim img As MediaContainers.Image = GetEpisodeImage(jEpisode, iSeason, iEpisode)
                        If img IsNot Nothing Then alImagesContainer.EpisodePosters.Add(img)
                        Exit For
                    End If
                Next
            Catch ex As Exception
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try

            Return alImagesContainer
        End Function

        Private Function GetEpisodeImage(ByVal jEpisode As JToken, ByVal iSeason As Integer, ByVal iEpisode As Integer) As MediaContainers.Image
            Dim strImage As String = Client.GetString(jEpisode("image"))
            If String.IsNullOrEmpty(strImage) Then Return Nothing
            Return New MediaContainers.Image With {
                .Episode = iEpisode,
                .Scraper = "TVDB",
                .Season = iSeason,
                .URLOriginal = Client.ImageURL(strImage),
                .URLThumb = Client.ImageURL(strImage)
            }
        End Function

        Private Function CreateImage(ByVal jArtwork As JToken, ByVal iSeason As Integer) As MediaContainers.Image
            Dim strShortLang As String = Client.FromTVDBLanguage(Client.GetString(jArtwork("language")))
            Dim iWidth As Integer = Client.GetInt(jArtwork("width"))
            Dim iHeight As Integer = Client.GetInt(jArtwork("height"))
            Dim strImage As String = Client.ImageURL(Client.GetString(jArtwork("image")))
            Dim strThumb As String = Client.ImageURL(Client.GetString(jArtwork("thumbnail")))
            Return New MediaContainers.Image With {
                .Height = If(iHeight > 0, iHeight.ToString, String.Empty),
                .LongLang = If(Not String.IsNullOrEmpty(strShortLang), Localization.ISOGetLangByCode2(strShortLang), String.Empty),
                .Scraper = "TVDB",
                .Season = iSeason,
                .ShortLang = strShortLang,
                .URLOriginal = strImage,
                .URLThumb = If(String.IsNullOrEmpty(strThumb), strImage, strThumb),
                .Width = If(iWidth > 0, iWidth.ToString, String.Empty)
            }
        End Function

#End Region 'Methods

    End Class

End Namespace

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

    Public Class SearchResults

#Region "Properties"

        Public ReadOnly Property Matches() As New List(Of MediaContainers.TVShow)

#End Region 'Properties

    End Class

    ''' <summary>
    ''' TV show scraper for TheTVDB API v4. Needs the user's own API key (and maybe a subscriber PIN).
    ''' </summary>
    Public Class Scraper

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        Friend WithEvents bwTVDB As New ComponentModel.BackgroundWorker

        Private _SpecialSettings As TVDB_Data.SpecialSettings
        Private _Client As Client
        Private _Language As String
        Private _PosterUrl As String

#End Region 'Fields

#Region "Enumerations"

        Private Enum SearchType
            TVShows = 0
            SearchDetails_TVShow = 1
        End Enum

#End Region 'Enumerations

#Region "Events"

        Public Event SearchInfoDownloaded(ByVal strPoster As String, ByVal sInfo As MediaContainers.TVShow)

        Public Event SearchResultsDownloaded(ByVal mResults As SearchResults)

#End Region 'Events

#Region "Methods"

        Public Sub New(ByVal Settings As TVDB_Data.SpecialSettings)
            _SpecialSettings = Settings
            _Client = New Client(Settings.APIKey, Settings.PIN)
            _Language = Client.ToTVDBLanguage(Settings.Language)
        End Sub

        Public Sub CancelAsync()
            If bwTVDB.IsBusy Then bwTVDB.CancelAsync()

            While bwTVDB.IsBusy
                Application.DoEvents()
                Threading.Thread.Sleep(50)
            End While
        End Sub

#Region "Search"

        Public Function GetSearchTVShowInfo(ByVal sShowName As String, ByRef oDBTV As Database.DBElement, ByVal iType As Enums.ScrapeType, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef FilteredOptions As Structures.ScrapeOptions) As MediaContainers.TVShow
            Dim r As SearchResults = SearchTVShowByName(sShowName)
            If r Is Nothing Then Return Nothing

            Select Case iType
                Case Enums.ScrapeType.AllAsk, Enums.ScrapeType.FilterAsk, Enums.ScrapeType.MarkedAsk, Enums.ScrapeType.MissingAsk, Enums.ScrapeType.NewAsk, Enums.ScrapeType.SelectedAsk, Enums.ScrapeType.SingleField
                    If r.Matches.Count = 1 Then
                        Return GetTVShowInfo(r.Matches.Item(0).UniqueIDs.TVDbId.ToString, ScrapeModifiers, FilteredOptions, False)
                    Else
                        Using dlgSearch As New dlgTVDBSearchResults(_SpecialSettings, Me)
                            If dlgSearch.ShowDialog(r, sShowName, oDBTV.ShowPath) = DialogResult.OK Then
                                If dlgSearch.Result.UniqueIDs.TVDbIdSpecified Then
                                    Return GetTVShowInfo(dlgSearch.Result.UniqueIDs.TVDbId.ToString, ScrapeModifiers, FilteredOptions, False)
                                End If
                            End If
                        End Using
                    End If

                Case Enums.ScrapeType.AllSkip, Enums.ScrapeType.FilterSkip, Enums.ScrapeType.MarkedSkip, Enums.ScrapeType.MissingSkip, Enums.ScrapeType.NewSkip, Enums.ScrapeType.SelectedSkip
                    If r.Matches.Count = 1 Then
                        Return GetTVShowInfo(r.Matches.Item(0).UniqueIDs.TVDbId.ToString, ScrapeModifiers, FilteredOptions, False)
                    End If

                Case Enums.ScrapeType.AllAuto, Enums.ScrapeType.FilterAuto, Enums.ScrapeType.MarkedAuto, Enums.ScrapeType.MissingAuto, Enums.ScrapeType.NewAuto, Enums.ScrapeType.SelectedAuto, Enums.ScrapeType.SingleScrape
                    If r.Matches.Count > 0 Then
                        Return GetTVShowInfo(r.Matches.Item(0).UniqueIDs.TVDbId.ToString, ScrapeModifiers, FilteredOptions, False)
                    End If
            End Select

            Return Nothing
        End Function

        Private Function SearchTVShowByName(ByVal sShow As String) As SearchResults
            If String.IsNullOrEmpty(sShow) Then Return New SearchResults
            Dim R As New SearchResults

            Dim jResults As JArray = TryCast(_Client.GetData(String.Concat("/search?type=series&query=", Uri.EscapeDataString(sShow))), JArray)
            If jResults Is Nothing Then Return R

            For Each jResult As JToken In jResults
                Dim iID As Integer = Client.GetInt(jResult("tvdb_id"))
                If iID < 1 Then
                    'some results only carry "series-12345" in "id"
                    Dim strId As String = Client.GetString(jResult("id"))
                    If strId.StartsWith("series-") Then Integer.TryParse(strId.Substring(7), iID)
                End If
                If iID < 1 Then Continue For

                Dim strTitle As String = Client.GetString(jResult.SelectToken(String.Concat("translations.", _Language)))
                If String.IsNullOrEmpty(strTitle) Then strTitle = Client.GetString(jResult("name"))
                If String.IsNullOrEmpty(strTitle) Then Continue For

                Dim nShow As New MediaContainers.TVShow With {
                    .Premiered = Client.GetString(jResult("year")),
                    .Title = strTitle
                }
                nShow.UniqueIDs.TVDbId = iID
                R.Matches.Add(nShow)
            Next

            Return R
        End Function

        Public Function GetTVDBbyIMDB(ByVal imdbId As String) As Integer
            If String.IsNullOrEmpty(imdbId) Then Return -1
            Dim jResults As JArray = TryCast(_Client.GetData(String.Concat("/search/remoteid/", Uri.EscapeDataString(imdbId))), JArray)
            If jResults Is Nothing Then Return -1
            For Each jResult As JToken In jResults
                Dim iID As Integer = Client.GetInt(jResult.SelectToken("series.id"))
                If iID > 0 Then Return iID
            Next
            Return -1
        End Function

#End Region 'Search

#Region "TV Show"

        ''' <summary>
        ''' Scrapes a TV show
        ''' </summary>
        ''' <param name="imdbIdOrTvdbId">TVDB ID, or an IMDB ID starting with "tt"</param>
        Public Function GetTVShowInfo(ByVal imdbIdOrTvdbId As String, ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal FilteredOptions As Structures.ScrapeOptions, ByVal GetPoster As Boolean) As MediaContainers.TVShow
            If String.IsNullOrEmpty(imdbIdOrTvdbId) OrElse imdbIdOrTvdbId.Length < 2 Then Return Nothing

            Dim intTvdbId As Integer = -1
            If imdbIdOrTvdbId.StartsWith("tt") Then
                intTvdbId = GetTVDBbyIMDB(imdbIdOrTvdbId)
            ElseIf Not Integer.TryParse(imdbIdOrTvdbId, intTvdbId) Then
                intTvdbId = -1
            End If
            If intTvdbId < 1 Then Return Nothing

            If bwTVDB.CancellationPending Then Return Nothing

            Dim bNeedCharacters As Boolean = FilteredOptions.bMainActors OrElse FilteredOptions.bEpisodeActors
            Dim jSeries As JToken = _Client.GetData(String.Format("/series/{0}/extended?meta=translations&short={1}", intTvdbId, If(bNeedCharacters, "false", "true")))
            If jSeries Is Nothing Then
                _Logger.Warn(String.Format("[TVDB] [GetTVShowInfo] No data for TVDB ID {0}", intTvdbId))
                Return Nothing
            End If

            Dim nTVShow As New MediaContainers.TVShow
            nTVShow.Scrapersource = "TVDB"
            nTVShow.UniqueIDs.TVDbId = intTvdbId
            AddRemoteIds(nTVShow.UniqueIDs, jSeries("remoteIds"))

            Dim lstActors As List(Of MediaContainers.Person) = GetActors(jSeries("characters"))
            Dim strOriginalLanguage As String = Client.GetString(jSeries("originalLanguage"))

            'OriginalLanguage (TVDB uses 3-letter codes, e.g. "eng"; Kodi prefers a name or 2-letter code)
            If Not String.IsNullOrEmpty(strOriginalLanguage) Then
                Dim strLanguageName As String = Localization.ISOGetLangByCode3(strOriginalLanguage)
                nTVShow.OriginalLanguage = If(String.IsNullOrEmpty(strLanguageName), strOriginalLanguage, strLanguageName)
            End If

            'Actors
            If FilteredOptions.bMainActors Then
                nTVShow.Actors.AddRange(lstActors)
            End If

            'EpisodeGuideURL
            If FilteredOptions.bMainEpisodeGuide Then
                nTVShow.EpisodeGuide.URL = String.Format("{0}/series/{1}/episodes/default/{2}", Client.ApiBase, intTvdbId, _Language)
            End If

            'Genres
            If FilteredOptions.bMainGenres Then
                Dim jGenres As JArray = TryCast(jSeries("genres"), JArray)
                If jGenres IsNot Nothing Then
                    For Each jGenre As JToken In jGenres
                        Dim strGenre As String = Client.GetString(jGenre("name"))
                        If Not String.IsNullOrEmpty(strGenre) Then nTVShow.Genres.Add(strGenre)
                    Next
                End If
            End If

            'MPAA (prefer the US rating, like the old TVDB API did)
            If FilteredOptions.bMainMPAA Then
                Dim jRatings As JArray = TryCast(jSeries("contentRatings"), JArray)
                If jRatings IsNot Nothing AndAlso jRatings.Count > 0 Then
                    Dim jRating As JToken = jRatings.FirstOrDefault(Function(f) Client.GetString(f("country")).Equals("usa", StringComparison.OrdinalIgnoreCase))
                    If jRating Is Nothing Then jRating = jRatings(0)
                    nTVShow.MPAA = Client.GetString(jRating("name"))
                End If
            End If

            'Plot
            If FilteredOptions.bMainPlot Then
                nTVShow.Plot = PickText(jSeries.SelectToken("translations.overviewTranslations"), "overview", Client.GetString(jSeries("overview")), strOriginalLanguage)
            End If

            'Poster (only for the search results dialog)
            If GetPoster Then
                _PosterUrl = Client.ImageURL(Client.GetString(jSeries("image")))
            End If

            'Premiered
            If FilteredOptions.bMainPremiered Then
                nTVShow.Premiered = Client.GetString(jSeries("firstAired"))
            End If

            'Rating: TVDB v4 has no user ratings anymore ("score" is a popularity value)

            'Runtime
            If FilteredOptions.bMainRuntime Then
                Dim iRuntime As Integer = Client.GetInt(jSeries("averageRuntime"))
                If iRuntime > 0 Then nTVShow.Runtime = iRuntime.ToString
            End If

            'Status
            If FilteredOptions.bMainStatus Then
                nTVShow.Status = Client.GetString(jSeries.SelectToken("status.name"))
            End If

            'Studios
            If FilteredOptions.bMainStudios Then
                Dim strNetwork As String = Client.GetString(jSeries.SelectToken("originalNetwork.name"))
                If String.IsNullOrEmpty(strNetwork) Then strNetwork = Client.GetString(jSeries.SelectToken("latestNetwork.name"))
                If Not String.IsNullOrEmpty(strNetwork) Then nTVShow.Studios.Add(strNetwork)
            End If

            'Title
            If FilteredOptions.bMainTitle Then
                nTVShow.Title = PickText(jSeries.SelectToken("translations.nameTranslations"), "name", Client.GetString(jSeries("name")), String.Empty)
            End If

            If bwTVDB.CancellationPending Then Return Nothing

            'Seasons and Episodes
            If ScrapeModifiers.withSeasons OrElse ScrapeModifiers.withEpisodes Then
                Dim lstEpisodes As List(Of EpisodeEntry) = GetEpisodeList(intTvdbId, strOriginalLanguage)

                If ScrapeModifiers.withEpisodes AndAlso (FilteredOptions.bEpisodeDirectors OrElse FilteredOptions.bEpisodeCredits OrElse FilteredOptions.bEpisodeGuestStars) Then
                    'directors, writers and guest stars are only in the extended episode records
                    Parallel.ForEach(lstEpisodes, New ParallelOptions With {.MaxDegreeOfParallelism = 6},
                                     Sub(aEpisode As EpisodeEntry)
                                         aEpisode.Extended = _Client.GetData(String.Format("/episodes/{0}/extended", aEpisode.Id))
                                     End Sub)
                End If

                For Each aEpisode As EpisodeEntry In lstEpisodes.OrderBy(Function(f) f.Season).ThenBy(Function(f) f.Episode)
                    If ScrapeModifiers.withSeasons Then
                        If Not nTVShow.KnownSeasons.Any(Function(f) f.Season = aEpisode.Season) Then
                            Dim nSeason As New MediaContainers.SeasonDetails With {.Season = aEpisode.Season}
                            If aEpisode.SeasonId > 0 Then nSeason.UniqueIDs.TVDbId = aEpisode.SeasonId
                            nTVShow.KnownSeasons.Add(nSeason)
                        End If
                    End If
                    If ScrapeModifiers.withEpisodes Then
                        nTVShow.KnownEpisodes.Add(BuildEpisode(aEpisode, lstActors, FilteredOptions))
                    End If
                Next
            End If

            Return nTVShow
        End Function

        Private Function GetActors(ByVal jCharacters As JToken) As List(Of MediaContainers.Person)
            Dim lstActors As New List(Of MediaContainers.Person)
            Dim jArray As JArray = TryCast(jCharacters, JArray)
            If jArray Is Nothing Then Return lstActors

            For Each jCharacter As JToken In jArray.Where(Function(f) Client.GetString(f("peopleType")).Equals("Actor", StringComparison.OrdinalIgnoreCase)).OrderBy(Function(f) Client.GetInt(f("sort")))
                Dim strName As String = Client.GetString(jCharacter("personName"))
                If String.IsNullOrEmpty(strName) Then Continue For
                Dim strImage As String = Client.GetString(jCharacter("personImgURL"))
                If String.IsNullOrEmpty(strImage) Then strImage = Client.GetString(jCharacter("image"))
                lstActors.Add(New MediaContainers.Person With {
                              .Name = strName,
                              .Order = lstActors.Count,
                              .Role = Client.GetString(jCharacter("name")),
                              .URLOriginal = Client.ImageURL(strImage),
                              .TVDB = Client.GetString(jCharacter("peopleId"))
                              })
            Next
            Return lstActors
        End Function

        Private Sub AddRemoteIds(ByVal UniqueIDs As MediaContainers.UniqueidContainer, ByVal jRemoteIds As JToken)
            Dim jArray As JArray = TryCast(jRemoteIds, JArray)
            If jArray Is Nothing Then Return
            For Each jRemoteId As JToken In jArray
                Dim strSource As String = Client.GetString(jRemoteId("sourceName"))
                Dim strId As String = Client.GetString(jRemoteId("id"))
                If String.IsNullOrEmpty(strId) Then Continue For
                If strSource.Equals("IMDB", StringComparison.OrdinalIgnoreCase) AndAlso strId.StartsWith("tt") Then
                    UniqueIDs.IMDbId = strId
                ElseIf strSource.StartsWith("TheMovieDB", StringComparison.OrdinalIgnoreCase) Then
                    Dim iTMDbId As Integer
                    If Integer.TryParse(strId, iTMDbId) AndAlso iTMDbId > 0 Then UniqueIDs.TMDbId = iTMDbId
                End If
            Next
        End Sub

        ''' <summary>
        ''' Picks a text in the scrape language, then (if enabled) in English, then the untranslated text
        ''' </summary>
        ''' <param name="strOriginalLanguage">if set, the untranslated text is only used when it is in the scrape language or English fallback is on</param>
        Private Function PickText(ByVal jTranslations As JToken, ByVal strField As String, ByVal strUntranslated As String, ByVal strOriginalLanguage As String) As String
            Dim strText As String = Client.GetTranslation(jTranslations, strField, _Language)
            If Not String.IsNullOrEmpty(strText) Then Return strText
            If _SpecialSettings.FallBackEng Then
                strText = Client.GetTranslation(jTranslations, strField, "eng")
                If Not String.IsNullOrEmpty(strText) Then Return strText
            End If
            If String.IsNullOrEmpty(strOriginalLanguage) OrElse _SpecialSettings.FallBackEng OrElse strOriginalLanguage.Equals(_Language, StringComparison.OrdinalIgnoreCase) Then
                Return strUntranslated
            End If
            Return String.Empty
        End Function

#End Region 'TV Show

#Region "Episodes"

        Public Function GetTVEpisodeInfo(ByVal tvdbID As Integer, ByVal SeasonNumber As Integer, ByVal EpisodeNumber As Integer, ByVal tEpisodeOrdering As Enums.EpisodeOrdering, ByRef FilteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
            Try
                Dim lstEpisodes As List(Of EpisodeEntry) = GetEpisodeList(tvdbID, Nothing)
                If lstEpisodes Is Nothing OrElse lstEpisodes.Count = 0 Then Return Nothing

                Dim EpisodeInfo As EpisodeEntry = Nothing
                Select Case tEpisodeOrdering
                    Case Enums.EpisodeOrdering.Absolute
                        EpisodeInfo = lstEpisodes.FirstOrDefault(Function(f) f.Absolute = EpisodeNumber)
                    Case Enums.EpisodeOrdering.DVD
                        EpisodeInfo = lstEpisodes.FirstOrDefault(Function(f) f.EpisodeDVD = EpisodeNumber AndAlso f.SeasonDVD = SeasonNumber)
                    Case Else
                        EpisodeInfo = lstEpisodes.FirstOrDefault(Function(f) f.Episode = EpisodeNumber AndAlso f.Season = SeasonNumber)
                End Select

                If EpisodeInfo Is Nothing Then Return Nothing
                Return BuildSingleEpisode(tvdbID, EpisodeInfo, FilteredOptions)
            Catch ex As Exception
                _Logger.Error(ex, String.Concat("[TVDB] Can't get information for TV show with ID: ", tvdbID))
                Return Nothing
            End Try
        End Function

        Public Function GetTVEpisodeInfo(ByVal tvdbId As Integer, ByVal aired As String, ByRef filteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
            Dim dAired As Date
            If Not Date.TryParse(aired, dAired) Then Return Nothing
            Dim strAired As String = dAired.ToString("yyyy-MM-dd")

            Dim lstEpisodes As List(Of EpisodeEntry) = GetEpisodeList(tvdbId, Nothing)
            If lstEpisodes Is Nothing Then Return Nothing

            Dim lstMatches = lstEpisodes.Where(Function(f) f.Aired = strAired).ToList
            If lstMatches.Count = 1 Then
                Return BuildSingleEpisode(tvdbId, lstMatches(0), filteredOptions)
            End If
            Return Nothing
        End Function

        Private Function BuildSingleEpisode(ByVal tvdbId As Integer, ByVal EpisodeInfo As EpisodeEntry, ByVal FilteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
            Dim lstActors As New List(Of MediaContainers.Person)
            If FilteredOptions.bEpisodeActors Then
                Dim jSeries As JToken = _Client.GetData(String.Format("/series/{0}/extended?meta=translations&short=false", tvdbId))
                If jSeries IsNot Nothing Then lstActors = GetActors(jSeries("characters"))
            End If
            EpisodeInfo.Extended = _Client.GetData(String.Format("/episodes/{0}/extended", EpisodeInfo.Id))
            Return BuildEpisode(EpisodeInfo, lstActors, FilteredOptions)
        End Function

        ''' <summary>
        ''' Loads all episodes of a show in aired order, with translated texts, absolute and DVD numbers
        ''' </summary>
        Private Function GetEpisodeList(ByVal intSeriesId As Integer, ByVal strOriginalLanguage As String) As List(Of EpisodeEntry)
            Dim lstEpisodes As New List(Of EpisodeEntry)

            If strOriginalLanguage Is Nothing Then
                Dim jSeries As JToken = _Client.GetData(String.Format("/series/{0}", intSeriesId))
                strOriginalLanguage = If(jSeries Is Nothing, String.Empty, Client.GetString(jSeries("originalLanguage")))
            End If

            'aired order, untranslated
            For Each jEpisode As JToken In _Client.GetEpisodes(intSeriesId, "official", String.Empty)
                Dim nEntry As New EpisodeEntry With {
                    .Json = jEpisode,
                    .Id = Client.GetInt(jEpisode("id")),
                    .Aired = Client.GetString(jEpisode("aired")),
                    .Season = Client.GetInt(jEpisode("seasonNumber")),
                    .Episode = Client.GetInt(jEpisode("number")),
                    .Absolute = Client.GetInt(jEpisode("absoluteNumber"))
                }
                Dim jSeasons As JArray = TryCast(jEpisode("seasons"), JArray)
                If jSeasons IsNot Nothing Then
                    Dim jSeason As JToken = jSeasons.FirstOrDefault(Function(f) Client.GetString(f.SelectToken("type.type")) = "official")
                    If jSeason IsNot Nothing Then nEntry.SeasonId = Client.GetInt(jSeason("id"))
                End If
                If nEntry.Id > 0 AndAlso nEntry.Season > -1 AndAlso nEntry.Episode > 0 Then lstEpisodes.Add(nEntry)
            Next
            If lstEpisodes.Count = 0 Then Return lstEpisodes

            'translated names and plots
            Dim dicTranslated As Dictionary(Of Integer, JToken) = GetEpisodeMap(intSeriesId, _Language)
            Dim dicEnglish As Dictionary(Of Integer, JToken) = Nothing
            If _SpecialSettings.FallBackEng AndAlso Not _Language = "eng" Then dicEnglish = GetEpisodeMap(intSeriesId, "eng")
            Dim bUseUntranslated As Boolean = String.IsNullOrEmpty(strOriginalLanguage) OrElse _SpecialSettings.FallBackEng OrElse strOriginalLanguage.Equals(_Language, StringComparison.OrdinalIgnoreCase)

            For Each nEntry As EpisodeEntry In lstEpisodes
                nEntry.Name = PickEpisodeText(nEntry, "name", dicTranslated, dicEnglish, bUseUntranslated)
                nEntry.Overview = PickEpisodeText(nEntry, "overview", dicTranslated, dicEnglish, bUseUntranslated)
            Next

            'DVD order
            Dim bHasDVDOrder As Boolean = False
            For Each jEpisode As JToken In _Client.GetEpisodes(intSeriesId, "dvd", String.Empty)
                Dim iId As Integer = Client.GetInt(jEpisode("id"))
                Dim nEntry As EpisodeEntry = lstEpisodes.FirstOrDefault(Function(f) f.Id = iId)
                Dim iSeasonDVD As Integer = Client.GetInt(jEpisode("seasonNumber"))
                Dim iEpisodeDVD As Integer = Client.GetInt(jEpisode("number"))
                If nEntry IsNot Nothing AndAlso iSeasonDVD > -1 AndAlso iEpisodeDVD > 0 Then
                    nEntry.SeasonDVD = iSeasonDVD
                    nEntry.EpisodeDVD = iEpisodeDVD
                    bHasDVDOrder = True
                End If
            Next
            If Not bHasDVDOrder Then
                'no DVD order on TheTVDB: use the aired order (same as DVD order for most shows)
                For Each nEntry As EpisodeEntry In lstEpisodes
                    nEntry.SeasonDVD = nEntry.Season
                    nEntry.EpisodeDVD = nEntry.Episode
                Next
            End If

            Return lstEpisodes
        End Function

        Private Function GetEpisodeMap(ByVal intSeriesId As Integer, ByVal strLanguage As String) As Dictionary(Of Integer, JToken)
            Dim dicEpisodes As New Dictionary(Of Integer, JToken)
            For Each jEpisode As JToken In _Client.GetEpisodes(intSeriesId, "official", strLanguage)
                Dim iId As Integer = Client.GetInt(jEpisode("id"))
                If iId > 0 AndAlso Not dicEpisodes.ContainsKey(iId) Then dicEpisodes.Add(iId, jEpisode)
            Next
            Return dicEpisodes
        End Function

        Private Function PickEpisodeText(ByVal nEntry As EpisodeEntry, ByVal strField As String, ByVal dicTranslated As Dictionary(Of Integer, JToken), ByVal dicEnglish As Dictionary(Of Integer, JToken), ByVal bUseUntranslated As Boolean) As String
            Dim jEpisode As JToken = Nothing
            If dicTranslated IsNot Nothing AndAlso dicTranslated.TryGetValue(nEntry.Id, jEpisode) Then
                Dim strText As String = Client.GetString(jEpisode(strField))
                If Not String.IsNullOrEmpty(strText) Then Return strText
            End If
            If dicEnglish IsNot Nothing AndAlso dicEnglish.TryGetValue(nEntry.Id, jEpisode) Then
                Dim strText As String = Client.GetString(jEpisode(strField))
                If Not String.IsNullOrEmpty(strText) Then Return strText
            End If
            If bUseUntranslated Then Return Client.GetString(nEntry.Json(strField))
            Return String.Empty
        End Function

        Private Function BuildEpisode(ByVal EpisodeInfo As EpisodeEntry, ByVal lstActors As List(Of MediaContainers.Person), ByVal FilteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
            Dim jEpisode As JToken = EpisodeInfo.Json
            Dim nEpisode As New MediaContainers.EpisodeDetails

            nEpisode.Scrapersource = "TVDB"

            'IDs
            nEpisode.UniqueIDs.TVDbId = EpisodeInfo.Id
            If EpisodeInfo.Extended IsNot Nothing Then AddRemoteIds(nEpisode.UniqueIDs, EpisodeInfo.Extended("remoteIds"))

            'Numbers
            nEpisode.Season = EpisodeInfo.Season
            nEpisode.Episode = EpisodeInfo.Episode
            If EpisodeInfo.Absolute > 0 Then nEpisode.EpisodeAbsolute = EpisodeInfo.Absolute
            If EpisodeInfo.SeasonDVD > -1 AndAlso EpisodeInfo.EpisodeDVD > 0 Then
                nEpisode.SeasonDVD = EpisodeInfo.SeasonDVD
                nEpisode.EpisodeDVD = EpisodeInfo.EpisodeDVD
            End If

            'Specials: where they air between regular episodes (like Kodi)
            If EpisodeInfo.Season = 0 Then
                Dim iAirsBeforeSeason As Integer = Client.GetInt(jEpisode("airsBeforeSeason"))
                Dim iAirsBeforeEpisode As Integer = Client.GetInt(jEpisode("airsBeforeEpisode"))
                Dim iAirsAfterSeason As Integer = Client.GetInt(jEpisode("airsAfterSeason"))
                If iAirsBeforeSeason > 0 Then nEpisode.DisplaySeason = iAirsBeforeSeason
                If iAirsBeforeEpisode > 0 Then nEpisode.DisplayEpisode = iAirsBeforeEpisode
                If iAirsAfterSeason > 0 Then
                    nEpisode.DisplaySeason = iAirsAfterSeason
                    nEpisode.DisplayEpisode = 4096
                End If
            End If

            'Actors (the show's main cast)
            If FilteredOptions.bEpisodeActors AndAlso lstActors IsNot Nothing Then
                nEpisode.Actors.AddRange(lstActors)
            End If

            'Aired
            If FilteredOptions.bEpisodeAired Then
                nEpisode.Aired = EpisodeInfo.Aired
            End If

            'Credits (Writers), Directors, Guest Stars
            If EpisodeInfo.Extended IsNot Nothing Then
                Dim jCharacters As JArray = TryCast(EpisodeInfo.Extended("characters"), JArray)
                If jCharacters IsNot Nothing Then
                    For Each jCharacter As JToken In jCharacters.OrderBy(Function(f) Client.GetInt(f("sort")))
                        Dim strName As String = Client.GetString(jCharacter("personName"))
                        If String.IsNullOrEmpty(strName) Then Continue For
                        Select Case Client.GetString(jCharacter("peopleType")).ToLowerInvariant
                            Case "director"
                                If FilteredOptions.bEpisodeDirectors AndAlso Not nEpisode.Directors.Contains(strName) Then nEpisode.Directors.Add(strName)
                            Case "writer"
                                If FilteredOptions.bEpisodeCredits AndAlso Not nEpisode.Credits.Contains(strName) Then nEpisode.Credits.Add(strName)
                            Case "guest star"
                                If FilteredOptions.bEpisodeGuestStars Then
                                    nEpisode.GuestStars.Add(New MediaContainers.Person With {
                                                            .Name = strName,
                                                            .Role = Client.GetString(jCharacter("name")),
                                                            .URLOriginal = Client.ImageURL(Client.GetString(jCharacter("personImgURL"))),
                                                            .TVDB = Client.GetString(jCharacter("peopleId"))
                                                            })
                                End If
                        End Select
                    Next
                End If
            End If

            'Plot
            If FilteredOptions.bEpisodePlot Then
                nEpisode.Plot = EpisodeInfo.Overview
            End If

            'Rating: TVDB v4 has no episode ratings anymore

            'Runtime
            Dim iRuntime As Integer = Client.GetInt(jEpisode("runtime"))
            If iRuntime > 0 Then nEpisode.Runtime = iRuntime.ToString

            'ThumbPoster
            Dim strImage As String = Client.GetString(jEpisode("image"))
            If Not String.IsNullOrEmpty(strImage) Then
                nEpisode.ThumbPoster.URLOriginal = Client.ImageURL(strImage)
            End If

            'Title
            If FilteredOptions.bEpisodeTitle Then
                nEpisode.Title = EpisodeInfo.Name
            End If

            Return nEpisode
        End Function

#End Region 'Episodes

#Region "Async (search dialog)"

        Public Sub SearchTVShowAsync(ByVal sShow As String, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef FilteredOptions As Structures.ScrapeOptions)
            If Not bwTVDB.IsBusy Then
                bwTVDB.WorkerReportsProgress = False
                bwTVDB.WorkerSupportsCancellation = True
                bwTVDB.RunWorkerAsync(New Arguments With {.Search = SearchType.TVShows,
                  .Parameter = sShow, .FilteredOptions = FilteredOptions, .ScrapeModifiers = ScrapeModifiers})
            End If
        End Sub

        Public Sub GetSearchTVShowInfoAsync(ByVal tvdbID As String, ByVal Show As MediaContainers.TVShow, ByVal FilteredOptions As Structures.ScrapeOptions)
            '' The rule is that if there is a tt is an IMDB otherwise is a TVDB
            If Not bwTVDB.IsBusy Then
                bwTVDB.WorkerReportsProgress = False
                bwTVDB.WorkerSupportsCancellation = True
                bwTVDB.RunWorkerAsync(New Arguments With {.Search = SearchType.SearchDetails_TVShow,
                  .Parameter = tvdbID, .TVShow = Show, .FilteredOptions = FilteredOptions})
            End If
        End Sub

        Private Sub bwTVDB_DoWork(ByVal sender As Object, ByVal e As System.ComponentModel.DoWorkEventArgs) Handles bwTVDB.DoWork
            Dim Args As Arguments = DirectCast(e.Argument, Arguments)
            Select Case Args.Search
                Case SearchType.TVShows
                    Dim r As SearchResults = SearchTVShowByName(Args.Parameter)
                    e.Result = New Results With {.ResultType = SearchType.TVShows, .Result = r}
                Case SearchType.SearchDetails_TVShow
                    Dim r As MediaContainers.TVShow = GetTVShowInfo(Args.Parameter, Args.ScrapeModifiers, Args.FilteredOptions, True)
                    e.Result = New Results With {.ResultType = SearchType.SearchDetails_TVShow, .Result = r}
            End Select
        End Sub

        Private Sub bwTVDB_RunWorkerCompleted(ByVal sender As Object, ByVal e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bwTVDB.RunWorkerCompleted
            If e.Error IsNot Nothing OrElse e.Result Is Nothing Then Return
            Dim Res As Results = DirectCast(e.Result, Results)
            Select Case Res.ResultType
                Case SearchType.TVShows
                    RaiseEvent SearchResultsDownloaded(DirectCast(Res.Result, SearchResults))
                Case SearchType.SearchDetails_TVShow
                    RaiseEvent SearchInfoDownloaded(_PosterUrl, DirectCast(Res.Result, MediaContainers.TVShow))
            End Select
        End Sub

#End Region 'Async (search dialog)

#End Region 'Methods

#Region "Nested Types"

        Private Class EpisodeEntry
            Public Json As JToken
            Public Extended As JToken
            Public Id As Integer = -1
            Public SeasonId As Integer = -1
            Public Aired As String = String.Empty
            Public Name As String = String.Empty
            Public Overview As String = String.Empty
            Public Season As Integer = -1
            Public Episode As Integer = -1
            Public Absolute As Integer = -1
            Public SeasonDVD As Integer = -1
            Public EpisodeDVD As Integer = -1
        End Class

        Private Structure Arguments

#Region "Fields"

            Dim FilteredOptions As Structures.ScrapeOptions
            Dim Parameter As String
            Dim ScrapeModifiers As Structures.ScrapeModifiers
            Dim Search As SearchType
            Dim TVShow As MediaContainers.TVShow

#End Region 'Fields

        End Structure

        Private Structure Results

#Region "Fields"

            Dim Result As Object
            Dim ResultType As SearchType

#End Region 'Fields

        End Structure

#End Region 'Nested Types

    End Class

End Namespace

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

' This file is shared by scraper.Data.TVDB and scraper.Image.TVDB (linked into both projects).

Imports Microsoft.VisualBasic
Imports NLog
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports System.Globalization
Imports System.Net

Namespace TVDBv4

    ''' <summary>
    ''' Minimal client for TheTVDB API v4 (https://thetvdb.github.io/v4-api/).
    ''' Every user needs an own API key (and, depending on the key type, a subscriber PIN).
    ''' </summary>
    Public Class Client

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        Public Const ApiBase As String = "https://api4.thetvdb.com/v4"
        Public Const ArtworkBase As String = "https://artworks.thetvdb.com"

        'Help texts shown in the settings and in error messages
        Public Const KeyHelpURL As String = "https://thetvdb.com/api-information/signup"
        Public Const SubscribeURL As String = "https://thetvdb.com/subscribe"
        Public Const KeyHelpText As String =
            "TheTVDB needs your own API key. It is free to request:" & vbCrLf &
            "1. Create a free account at thetvdb.com (or log in)." & vbCrLf &
            "2. While logged in, open " & KeyHelpURL & vbCrLf &
            "3. Fill in the form. Project name: Ember Media Manager, personal use." & vbCrLf &
            "4. Copy the API key you receive and paste it into ""API Key"" in Ember" & vbCrLf &
            "    (Settings > TV Shows > Scrapers - Data > TVDB, the Paste button does it for you)." & vbCrLf &
            "5. If TheTVDB says your key needs a subscriber PIN, subscribe at" & vbCrLf &
            "    " & SubscribeURL & " and paste the PIN from your dashboard into ""PIN""." & vbCrLf &
            "    Otherwise leave PIN empty." & vbCrLf &
            "6. Click OK/Apply to save the settings."
        'The same steps for the settings page, split around the two web addresses (shown there with Open and Copy buttons)
        Public Const KeyStepsSignup As String =
            "TheTVDB needs your own API key. It is free to request:" & vbCrLf &
            "1. Create a free account at thetvdb.com (or log in)." & vbCrLf &
            "2. While logged in, open this page (click Open, or click Copy and paste it into your browser):"
        Public Const KeyStepsKey As String =
            "3. Fill in the form. Project name: Ember Media Manager, personal use." & vbCrLf &
            "4. Copy the API key you receive and click Paste next to ""API Key"" above." & vbCrLf &
            "5. Only if TheTVDB says your key needs a subscriber PIN: subscribe on this page and paste the PIN from your dashboard with the Paste button next to ""PIN"". Otherwise leave PIN empty."
        Public Const KeyStepsSave As String =
            "6. Click Test key to check it, then OK/Apply to save the settings."

        Private Const CacheMinutes As Integer = 30
        Private Const TokenDays As Integer = 25
        Private Const LoginRetryMinutes As Integer = 5

        Private Shared ReadOnly _TokenLock As New Object
        Private Shared ReadOnly _Tokens As New Dictionary(Of String, TokenItem)
        Private Shared ReadOnly _CacheLock As New Object
        Private Shared ReadOnly _Cache As New Dictionary(Of String, CacheItem)
        Private Shared ReadOnly _LanguageLock As New Object
        Private Shared _LanguageMap As Dictionary(Of String, String) = Nothing

        Private ReadOnly _ApiKey As String
        Private ReadOnly _Pin As String

#End Region 'Fields

#Region "Constructors"

        Public Sub New(ByVal strApiKey As String, ByVal strPin As String)
            _ApiKey = If(strApiKey, String.Empty).Trim
            _Pin = If(strPin, String.Empty).Trim
        End Sub

#End Region 'Constructors

#Region "Properties"

        Public ReadOnly Property HasApiKey As Boolean
            Get
                Return Not String.IsNullOrEmpty(_ApiKey)
            End Get
        End Property

        ''' <summary>
        ''' Set when TheTVDB refused the API key / PIN (empty if the last login worked)
        ''' </summary>
        Public Shared Property LastLoginError As String = String.Empty

#End Region 'Properties

#Region "Methods"

        ''' <summary>
        ''' Checks the API key and PIN by logging in. Returns an empty string on success, otherwise the reason.
        ''' </summary>
        Public Function TestLogin() As String
            If Not HasApiKey Then Return "No API key entered."
            SyncLock _TokenLock
                _Tokens.Remove(TokenKey)
            End SyncLock
            If String.IsNullOrEmpty(GetToken(True)) Then
                Return If(String.IsNullOrEmpty(LastLoginError), "Login failed.", LastLoginError)
            End If
            Return String.Empty
        End Function

        ''' <summary>
        ''' GET an API path (without the /v4 prefix) and return the "data" part of the answer.
        ''' Returns Nothing if the item does not exist or the request failed.
        ''' </summary>
        Public Function GetData(ByVal strPath As String) As JToken
            Dim jRoot As JToken = GetRoot(strPath)
            If jRoot Is Nothing Then Return Nothing
            Return jRoot("data")
        End Function

        ''' <summary>
        ''' GET an API path (without the /v4 prefix) and return the whole answer (data, links, status)
        ''' </summary>
        Public Function GetRoot(ByVal strPath As String) As JToken
            If Not HasApiKey Then Return Nothing
            Dim strURL As String = String.Concat(ApiBase, strPath)

            SyncLock _CacheLock
                Dim cItem As CacheItem = Nothing
                If _Cache.TryGetValue(strURL, cItem) AndAlso cItem.Expires > Date.Now Then
                    Return ParseJson(cItem.Content)
                End If
            End SyncLock

            Dim strContent As String = Nothing
            Dim bCacheable As Boolean = False
            For iTry As Integer = 1 To 2
                Dim strToken As String = GetToken(iTry > 1)
                If String.IsNullOrEmpty(strToken) Then Return Nothing

                Try
                    Using wc As New WebClient
                        wc.Encoding = System.Text.Encoding.UTF8
                        wc.Headers.Add(HttpRequestHeader.UserAgent, "EmberMediaManager")
                        wc.Headers.Add(HttpRequestHeader.Accept, "application/json")
                        wc.Headers.Add(HttpRequestHeader.Authorization, String.Concat("Bearer ", strToken))
                        strContent = wc.DownloadString(strURL)
                    End Using
                    bCacheable = True
                    Exit For
                Catch ex As WebException
                    Dim hResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
                    If hResponse IsNot Nothing AndAlso hResponse.StatusCode = HttpStatusCode.NotFound Then
                        strContent = Nothing
                        bCacheable = True
                        Exit For
                    ElseIf hResponse IsNot Nothing AndAlso hResponse.StatusCode = HttpStatusCode.Unauthorized AndAlso iTry = 1 Then
                        'token expired: log in again and retry once
                        Continue For
                    Else
                        _Logger.Error(ex, String.Format("[TVDB] Request failed: {0}", strURL))
                        Return Nothing
                    End If
                Catch ex As Exception
                    _Logger.Error(ex, String.Format("[TVDB] Request failed: {0}", strURL))
                    Return Nothing
                End Try
            Next

            If bCacheable Then
                SyncLock _CacheLock
                    _Cache(strURL) = New CacheItem With {.Content = strContent, .Expires = Date.Now.AddMinutes(CacheMinutes)}
                End SyncLock
            End If

            Return ParseJson(strContent)
        End Function

        ''' <summary>
        ''' Loads all pages of an episode list
        ''' </summary>
        ''' <param name="strSeasonType">official (aired order), dvd, absolute, alternate, regional ...</param>
        ''' <param name="strLanguage">3-letter TVDB language for translated names and plots, or empty for the original language</param>
        Public Function GetEpisodes(ByVal intSeriesId As Integer, ByVal strSeasonType As String, ByVal strLanguage As String) As List(Of JToken)
            Dim lstEpisodes As New List(Of JToken)
            For iPage As Integer = 0 To 99
                Dim jRoot As JToken = GetRoot(String.Format("/series/{0}/episodes/{1}{2}?page={3}",
                                                            intSeriesId,
                                                            strSeasonType,
                                                            If(String.IsNullOrEmpty(strLanguage), String.Empty, String.Concat("/", strLanguage)),
                                                            iPage))
                If jRoot Is Nothing Then Exit For
                Dim jEpisodes As JArray = TryCast(jRoot.SelectToken("data.episodes"), JArray)
                If jEpisodes Is Nothing OrElse jEpisodes.Count = 0 Then Exit For
                lstEpisodes.AddRange(jEpisodes)
                If String.IsNullOrEmpty(GetString(jRoot.SelectToken("links.next"))) Then Exit For
            Next
            Return lstEpisodes
        End Function

        Private ReadOnly Property TokenKey As String
            Get
                Return String.Concat(_ApiKey, "|", _Pin)
            End Get
        End Property

        Private Function GetToken(ByVal bForceNew As Boolean) As String
            SyncLock _TokenLock
                Dim tItem As TokenItem = Nothing
                If _Tokens.TryGetValue(TokenKey, tItem) AndAlso tItem.Expires > Date.Now Then
                    If Not String.IsNullOrEmpty(tItem.Token) AndAlso Not bForceNew Then Return tItem.Token
                    'a failed login is not repeated for a few minutes
                    If String.IsNullOrEmpty(tItem.Token) Then Return Nothing
                End If

                Dim jBody As New JObject
                jBody("apikey") = _ApiKey
                If Not String.IsNullOrEmpty(_Pin) Then jBody("pin") = _Pin

                Try
                    Dim strResponse As String
                    Using wc As New WebClient
                        wc.Encoding = System.Text.Encoding.UTF8
                        wc.Headers.Add(HttpRequestHeader.UserAgent, "EmberMediaManager")
                        wc.Headers.Add(HttpRequestHeader.Accept, "application/json")
                        wc.Headers.Add(HttpRequestHeader.ContentType, "application/json")
                        strResponse = wc.UploadString(String.Concat(ApiBase, "/login"), "POST", jBody.ToString(Formatting.None))
                    End Using
                    Dim jLogin As JToken = ParseJson(strResponse)
                    Dim strToken As String = If(jLogin Is Nothing, String.Empty, GetString(jLogin.SelectToken("data.token")))
                    If Not String.IsNullOrEmpty(strToken) Then
                        _Tokens(TokenKey) = New TokenItem With {.Token = strToken, .Expires = Date.Now.AddDays(TokenDays)}
                        LastLoginError = String.Empty
                        Return strToken
                    End If
                    LastLoginError = "TheTVDB did not return a login token."
                Catch ex As WebException
                    Dim hResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
                    If hResponse IsNot Nothing AndAlso hResponse.StatusCode = HttpStatusCode.Unauthorized Then
                        LastLoginError = "TheTVDB did not accept the API key or PIN. Please check them in the TVDB scraper settings."
                    Else
                        LastLoginError = String.Concat("Could not reach TheTVDB: ", ex.Message)
                    End If
                    _Logger.Error(ex, "[TVDB] Login failed")
                Catch ex As Exception
                    LastLoginError = String.Concat("TVDB login failed: ", ex.Message)
                    _Logger.Error(ex, "[TVDB] Login failed")
                End Try

                _Tokens(TokenKey) = New TokenItem With {.Token = Nothing, .Expires = Date.Now.AddMinutes(LoginRetryMinutes)}
                Return Nothing
            End SyncLock
        End Function

#Region "Shared helpers"

        ''' <summary>
        ''' Converts an Ember language ("en", "en-US", "de-DE") to a TVDB v4 language code ("eng", "deu")
        ''' </summary>
        Public Shared Function ToTVDBLanguage(ByVal strLanguage As String) As String
            If String.IsNullOrEmpty(strLanguage) Then Return "eng"
            Dim strLower As String = strLanguage.Trim.ToLowerInvariant.Replace("_", "-")
            If strLower = "pt-br" Then Return "pt"
            If strLower = "zh-tw" OrElse strLower = "zh-hk" Then Return "zhtw"
            Dim strTwo As String = strLower.Split("-"c)(0)
            If strTwo.Length = 3 Then Return strTwo
            Try
                Dim strThree As String = New CultureInfo(strTwo).ThreeLetterISOLanguageName
                If Not String.IsNullOrEmpty(strThree) AndAlso strThree.Length = 3 Then Return strThree
            Catch ex As Exception
            End Try
            Return "eng"
        End Function

        ''' <summary>
        ''' Converts a TVDB v4 language code ("eng") to a 2-letter code ("en") for Ember's image language fields
        ''' </summary>
        Public Shared Function FromTVDBLanguage(ByVal strTVDBLanguage As String) As String
            If String.IsNullOrEmpty(strTVDBLanguage) Then Return String.Empty
            Dim strCode As String = strTVDBLanguage.ToLowerInvariant
            If strCode = "pt" Then Return "pt"
            If strCode = "zhtw" Then Return "zh"
            SyncLock _LanguageLock
                If _LanguageMap Is Nothing Then
                    _LanguageMap = New Dictionary(Of String, String)
                    For Each cCulture As CultureInfo In CultureInfo.GetCultures(CultureTypes.NeutralCultures)
                        Dim strThree As String = cCulture.ThreeLetterISOLanguageName
                        If Not String.IsNullOrEmpty(strThree) AndAlso Not _LanguageMap.ContainsKey(strThree) AndAlso cCulture.TwoLetterISOLanguageName.Length = 2 Then
                            _LanguageMap.Add(strThree, cCulture.TwoLetterISOLanguageName)
                        End If
                    Next
                End If
                Dim strTwo As String = Nothing
                If _LanguageMap.TryGetValue(strCode, strTwo) Then Return strTwo
            End SyncLock
            Return String.Empty
        End Function

        ''' <summary>
        ''' Makes an artwork path absolute
        ''' </summary>
        Public Shared Function ImageURL(ByVal strPath As String) As String
            If String.IsNullOrEmpty(strPath) Then Return String.Empty
            If strPath.StartsWith("http", StringComparison.OrdinalIgnoreCase) Then Return strPath
            If strPath.StartsWith("/") Then Return String.Concat(ArtworkBase, strPath)
            Return String.Concat(ArtworkBase, "/banners/", strPath)
        End Function

        ''' <summary>
        ''' Picks a translation for a language from a v4 translations array ([{language, name/overview}])
        ''' </summary>
        Public Shared Function GetTranslation(ByVal jTranslations As JToken, ByVal strField As String, ByVal strLanguage As String) As String
            Dim jArray As JArray = TryCast(jTranslations, JArray)
            If jArray Is Nothing OrElse String.IsNullOrEmpty(strLanguage) Then Return String.Empty
            For Each jTranslation As JToken In jArray
                If GetString(jTranslation("language")).Equals(strLanguage, StringComparison.OrdinalIgnoreCase) Then
                    Dim strValue As String = GetString(jTranslation(strField))
                    If Not String.IsNullOrEmpty(strValue) Then Return strValue
                End If
            Next
            Return String.Empty
        End Function

        Public Shared Function ParseJson(ByVal strContent As String) As JToken
            If String.IsNullOrEmpty(strContent) Then Return Nothing
            Try
                'keep dates as plain strings (yyyy-MM-dd), don't convert them to local date formats
                Using sReader As New IO.StringReader(strContent)
                    Dim jReader As New JsonTextReader(sReader)
                    jReader.DateParseHandling = DateParseHandling.None
                    Return JToken.ReadFrom(jReader)
                End Using
            Catch ex As Exception
                _Logger.Error(ex, "[TVDB] Invalid JSON")
                Return Nothing
            End Try
        End Function

        Public Shared Function GetString(ByVal jToken As JToken) As String
            If jToken Is Nothing OrElse jToken.Type = JTokenType.Null OrElse jToken.Type = JTokenType.Undefined Then Return String.Empty
            Dim jValue As JValue = TryCast(jToken, JValue)
            If jValue Is Nothing OrElse jValue.Value Is Nothing Then Return String.Empty
            Return Convert.ToString(jValue.Value, CultureInfo.InvariantCulture).Trim
        End Function

        Public Shared Function GetInt(ByVal jToken As JToken) As Integer
            Dim iValue As Integer
            If Integer.TryParse(GetString(jToken), NumberStyles.Integer, CultureInfo.InvariantCulture, iValue) Then Return iValue
            Return -1
        End Function

        Public Shared Function GetDouble(ByVal jToken As JToken) As Double
            Dim dblValue As Double
            If Double.TryParse(GetString(jToken), NumberStyles.Float, CultureInfo.InvariantCulture, dblValue) Then Return dblValue
            Return -1
        End Function

#End Region 'Shared helpers

#End Region 'Methods

#Region "Nested Types"

        Private Class CacheItem
            Public Content As String
            Public Expires As Date
        End Class

        Private Class TokenItem
            Public Token As String
            Public Expires As Date
        End Class

#End Region 'Nested Types

    End Class

End Namespace

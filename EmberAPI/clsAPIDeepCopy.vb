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

Imports System.Collections
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Reflection
Imports System.Runtime.CompilerServices

''' <summary>
''' Makes a deep copy of an object graph, field by field.
''' </summary>
''' <remarks>
''' Replaces the old "serialize with BinaryFormatter and read it back" copies,
''' because BinaryFormatter no longer works on .NET 9 and later. It follows the
''' same rules as that round trip did:
''' - every instance field is copied, including private ones, except fields
'''   marked &lt;NonSerialized&gt;
''' - an object referenced twice in the original is copied once, so the copy has
'''   the same shape, and reference cycles are handled
''' - images are copied by saving and reloading them, as BinaryFormatter did
''' Delegates (event handlers) and types that are not marked &lt;Serializable&gt;
''' are not copied: the copy points to the same instance. BinaryFormatter would
''' have failed on those, so the existing callers never pass them.
''' </remarks>
Public NotInheritable Class DeepCopy

#Region "Fields"

    Private Shared ReadOnly _fields As New ConcurrentDictionary(Of Type, FieldInfo())
    Private Shared ReadOnly _plainValueTypes As New ConcurrentDictionary(Of Type, Boolean)

#End Region 'Fields

#Region "Constructors"

    Private Sub New()
    End Sub

#End Region 'Constructors

#Region "Methods"

    'IsSerializable / IsNotSerialized mark what the old BinaryFormatter copied; they are obsolete only as part of that formatter
#Disable Warning SYSLIB0050

    ''' <summary>
    ''' Returns a deep copy of <paramref name="source"/>.
    ''' </summary>
    Public Shared Function Clone(Of T)(ByVal source As T) As T
        If source Is Nothing Then Return source
        Dim copies As New Dictionary(Of Object, Object)(ReferenceComparer.Instance)
        Return DirectCast(CopyObject(source, copies), T)
    End Function

    Private Shared Function CopyObject(ByVal original As Object, ByVal copies As Dictionary(Of Object, Object)) As Object
        If original Is Nothing Then Return Nothing

        Dim tType As Type = original.GetType()
        If IsPlain(tType) Then Return original

        Dim existing As Object = Nothing
        If Not tType.IsValueType AndAlso copies.TryGetValue(original, existing) Then Return existing

        If TypeOf original Is [Delegate] Then Return original
        If TypeOf original Is Image Then Return Remember(original, CopyImage(DirectCast(original, Image)), copies)
        If TypeOf original Is Font Then Return Remember(original, DirectCast(original, Font).Clone(), copies)
        If TypeOf original Is Icon Then Return Remember(original, DirectCast(original, Icon).Clone(), copies)
        If TypeOf original Is MemoryStream Then Return Remember(original, CopyMemoryStream(DirectCast(original, MemoryStream)), copies)
        If tType.IsArray Then Return CopyArray(DirectCast(original, Array), copies)
        If Not tType.IsSerializable Then Return original

        If tType.IsGenericType Then
            Dim tDefinition As Type = tType.GetGenericTypeDefinition()
            'hash based collections are rebuilt, because the hash codes of copied keys can differ from the originals
            If tDefinition Is GetType(Dictionary(Of ,)) OrElse tDefinition Is GetType(HashSet(Of )) Then
                Return CopyHashCollection(original, tType, copies)
            End If
        End If
        If tType Is GetType(Hashtable) Then Return CopyHashtable(DirectCast(original, Hashtable), copies)

        If tType.IsValueType Then
            'a structure: the fields must be set on this one box. VB copies a boxed structure
            'whenever it is passed around as Object, so the box is held as ValueType here
            Dim nBox As ValueType = DirectCast(RuntimeHelpers.GetUninitializedObject(tType), ValueType)
            For Each tField As FieldInfo In GetFields(tType)
                If tField.IsNotSerialized Then Continue For
                tField.SetValue(nBox, CopyObject(tField.GetValue(original), copies))
            Next
            Return nBox
        End If

        Dim nCopy As Object = RuntimeHelpers.GetUninitializedObject(tType)
        copies.Add(original, nCopy)
        For Each tField As FieldInfo In GetFields(tType)
            If tField.IsNotSerialized Then Continue For
            tField.SetValue(nCopy, CopyObject(tField.GetValue(original), copies))
        Next
        Return nCopy
    End Function

    Private Shared Function Remember(ByVal original As Object, ByVal nCopy As Object, ByVal copies As Dictionary(Of Object, Object)) As Object
        copies.Add(original, nCopy)
        Return nCopy
    End Function

    Private Shared Function CopyArray(ByVal original As Array, ByVal copies As Dictionary(Of Object, Object)) As Object
        Dim tElementType As Type = original.GetType().GetElementType()
        If IsPlain(tElementType) Then Return Remember(original, original.Clone(), copies)

        Dim iLengths(original.Rank - 1) As Integer
        Dim iLowerBounds(original.Rank - 1) As Integer
        For iDimension As Integer = 0 To original.Rank - 1
            iLengths(iDimension) = original.GetLength(iDimension)
            iLowerBounds(iDimension) = original.GetLowerBound(iDimension)
        Next
        Dim nArray As Array = Array.CreateInstance(tElementType, iLengths, iLowerBounds)
        copies.Add(original, nArray)
        If original.Length = 0 Then Return nArray

        Dim iIndex(original.Rank - 1) As Integer
        Array.Copy(iLowerBounds, iIndex, iLowerBounds.Length)
        Do
            nArray.SetValue(CopyObject(original.GetValue(iIndex), copies), iIndex)
            'step to the next index, last dimension first
            Dim iDimension As Integer = original.Rank - 1
            Do While iDimension >= 0
                iIndex(iDimension) += 1
                If iIndex(iDimension) < iLowerBounds(iDimension) + iLengths(iDimension) Then Exit Do
                iIndex(iDimension) = iLowerBounds(iDimension)
                iDimension -= 1
            Loop
            If iDimension < 0 Then Exit Do
        Loop
        Return nArray
    End Function

    Private Shared Function CopyHashCollection(ByVal original As Object, ByVal tType As Type, ByVal copies As Dictionary(Of Object, Object)) As Object
        'comparers hold no data, so the copy uses the same one
        Dim oComparer As Object = tType.GetProperty("Comparer").GetValue(original, Nothing)
        Dim nCopy As Object = Activator.CreateInstance(tType, oComparer)
        copies.Add(original, nCopy)
        If TypeOf original Is IDictionary Then
            Dim nDictionary As IDictionary = DirectCast(nCopy, IDictionary)
            For Each tEntry As DictionaryEntry In DirectCast(original, IDictionary)
                nDictionary.Add(CopyObject(tEntry.Key, copies), CopyObject(tEntry.Value, copies))
            Next
        Else
            Dim mAdd As MethodInfo = tType.GetMethod("Add")
            For Each tItem As Object In DirectCast(original, IEnumerable)
                mAdd.Invoke(nCopy, New Object() {CopyObject(tItem, copies)})
            Next
        End If
        Return nCopy
    End Function

    Private Shared Function CopyHashtable(ByVal original As Hashtable, ByVal copies As Dictionary(Of Object, Object)) As Object
        Dim oComparer As Object = GetType(Hashtable).GetProperty("EqualityComparer", BindingFlags.Instance Or BindingFlags.NonPublic).GetValue(original, Nothing)
        Dim nCopy As Hashtable = If(oComparer Is Nothing, New Hashtable(), New Hashtable(DirectCast(oComparer, IEqualityComparer)))
        copies.Add(original, nCopy)
        For Each tEntry As DictionaryEntry In original
            nCopy.Add(CopyObject(tEntry.Key, copies), CopyObject(tEntry.Value, copies))
        Next
        Return nCopy
    End Function

    Private Shared Function CopyImage(ByVal original As Image) As Image
        'same as BinaryFormatter: save in the original format (PNG if that is not possible) and load it again
        Dim nStream As New MemoryStream()
        Try
            original.Save(nStream, original.RawFormat)
        Catch ex As Exception
            nStream.SetLength(0)
            original.Save(nStream, ImageFormat.Png)
        End Try
        nStream.Position = 0
        'the stream must stay open for the lifetime of the image
        Return Image.FromStream(nStream)
    End Function

    Private Shared Function CopyMemoryStream(ByVal original As MemoryStream) As MemoryStream
        Dim nStream As New MemoryStream()
        Dim bytes As Byte() = original.ToArray()
        nStream.Write(bytes, 0, bytes.Length)
        nStream.Position = If(original.CanSeek, original.Position, 0)
        Return nStream
    End Function

    Private Shared Function GetFields(ByVal tType As Type) As FieldInfo()
        Return _fields.GetOrAdd(tType, Function(t)
                                           Dim lFields As New List(Of FieldInfo)
                                           Dim tCurrent As Type = t
                                           While tCurrent IsNot Nothing AndAlso tCurrent IsNot GetType(Object) AndAlso tCurrent IsNot GetType(ValueType)
                                               lFields.AddRange(tCurrent.GetFields(BindingFlags.Instance Or BindingFlags.Public Or BindingFlags.NonPublic Or BindingFlags.DeclaredOnly))
                                               tCurrent = tCurrent.BaseType
                                           End While
                                           Return lFields.ToArray()
                                       End Function)
    End Function

    ''' <summary>
    ''' True for types that can be shared between original and copy: strings,
    ''' primitives, enums and other value types that hold no references.
    ''' </summary>
    Private Shared Function IsPlain(ByVal tType As Type) As Boolean
        If tType Is GetType(String) OrElse tType.IsPrimitive OrElse tType.IsEnum OrElse tType.IsPointer Then Return True
        If GetType(Type).IsAssignableFrom(tType) Then Return True
        If Not tType.IsValueType Then Return False
        Return _plainValueTypes.GetOrAdd(tType, Function(t)
                                                    For Each tField As FieldInfo In GetFields(t)
                                                        If tField.FieldType Is t OrElse Not IsPlain(tField.FieldType) Then Return False
                                                    Next
                                                    Return True
                                                End Function)
    End Function

#Enable Warning SYSLIB0050

#End Region 'Methods

#Region "Nested Types"

    Private NotInheritable Class ReferenceComparer
        Implements IEqualityComparer(Of Object)

        Public Shared ReadOnly Instance As New ReferenceComparer

        Public Shadows Function Equals(ByVal x As Object, ByVal y As Object) As Boolean Implements IEqualityComparer(Of Object).Equals
            Return x Is y
        End Function

        Public Shadows Function GetHashCode(ByVal obj As Object) As Integer Implements IEqualityComparer(Of Object).GetHashCode
            Return RuntimeHelpers.GetHashCode(obj)
        End Function

    End Class

#End Region 'Nested Types

End Class

namespace MikeNakis.Kit;

using System.Collections.Generic;
using System.Linq;
using MikeNakis.Kit.Collections;
using MikeNakis.Kit.CSharpTypeNames.Extensions;
using MikeNakis.Kit.Extensions;
using MikeNakis.Kit.Logging;
using static MikeNakis.Kit.GlobalStatics;
using LegacyCollections = System.Collections;
using Math = System.Math;
using MemoryExtensions = System.MemoryExtensions;
using Sys = System;
using SysCompiler = System.Runtime.CompilerServices;
using SysDiag = System.Diagnostics;
using SysGlob = System.Globalization;
using SysInterop = System.Runtime.InteropServices;
using SysReflect = System.Reflection;
using SysText = System.Text;
using SysThread = System.Threading;

public static class KitHelpers
{
	public static readonly SysText.Encoding Latin1Encoding = SysText.Encoding.GetEncoding( "iso-8859-1" );

	public static string GetCallerFilePath( [SysCompiler.CallerFilePath] string? callerFilePathName = null )
	{
		return callerFilePathName.OrThrow();
	}

	static X defaultExtractor<X>( X a ) => a;
	//static int defaultComparator<T>( T a, T b ) where T : Sys.IComparable<T> => a.CompareTo( b );

	public const double Epsilon = 1e-15;

	public const float FEpsilon = 1.192093E-07f;

	public static readonly SysThread.ThreadLocal<bool> FailureTesting = new( false );

	public static string SafeToString( object? value )
	{
		SysText.StringBuilder stringBuilder = new();
		TextConsumer textConsumer = new StringBuilderTextConsumer( stringBuilder );
		SafeToString( value, textConsumer );
		return stringBuilder.ToString();
	}

	public static void SafeToString( object? value, TextConsumer textConsumer )
	{
		ISet<object> visitedObjects = new HashSet<object>( ReferenceEqualityComparer.Instance );
		recurse( value );
		return;

		void recurse( object? value )
		{
			if( value == null )
			{
				//PEARL: In dotnet, all default conversions of `object` to `string` will convert `null` to the empty
				//       string instead of the string "null".
				//       Thus, when we print a string, we can never tell whether it was `null` or empty, because it
				//       always looks empty.
				//       I guess this is happening because dotnet is also used by Visual Basic, and Visual Basic
				//       programmers might have epileptic seizures if they ever see the word `null`.
				//       We fix this insanity here.
				//       We begin by ensuring that the runtime behaves like that, so that if it ever gets fixed, we will
				//       take notice. (Phat chance!)
				Assert( $"{value}" == "" );
				textConsumer.Write( "null" );
			}
			else if( value is char c )
				EscapeForCSharp( c, textConsumer );
			else if( value is string s )
				EscapeForCSharp( s, textConsumer );
			else if( value is Sys.Type t )
				textConsumer.Write( t.GetCSharpName( CSharpTypeNames.Options.EmitTypeDefinitionKeyword ) );
			else if( value is LegacyCollections.IEnumerable enumerable )
				enumerable.Cast<object>().MakeString( recurse, "[ ", ", ", " ]", "[]", textConsumer );
			else if( value.GetType().IsValueType || visitedObjects.Add( value ) )
				textConsumer.Write( value.ToString() ?? "\u2620" ); //U+2620 Skull and Crossbones Unicode Character to indicate that `ToString()` returned `null`.
			else
				textConsumer.Write( $"{value.GetType()}@{SysCompiler.RuntimeHelpers.GetHashCode( value )}" );
		}
	}

	public static string SafeCharacterToString( char value )
	{
		return IsPrintable( value ) ? $"'{value}'" : $"\\u{(int)value:x8}";
	}

	public static string EscapeForCSharp( string content ) => EscapeForCSharp( content, '"' );

	public static string EscapeForCSharp( char content ) => EscapeForCSharp( content.ToString(), '\'' );

	public static void EscapeForCSharp( string content, TextConsumer textConsumer ) => EscapeForCSharp( content, '"', textConsumer );

	public static void EscapeForCSharp( char content, TextConsumer textConsumer ) => EscapeForCSharp( content.ToString(), '\'', textConsumer );

	public static string EscapeForCSharp( string content, char quote )
	{
		SysText.StringBuilder stringBuilder = new();
		EscapeForCSharp( content, quote, stringBuilder );
		return stringBuilder.ToString();
	}

	public static void EscapeForCSharp( string content, char quote, SysText.StringBuilder stringBuilder )
	{
		TextConsumer textConsumer = new StringBuilderTextConsumer( stringBuilder );
		ScribeStringLiteral( quote, content, textConsumer );
	}

	public static void EscapeForCSharp( string content, char quote, TextConsumer textConsumer )
	{
		ScribeStringLiteral( quote, content, textConsumer );
	}

	public static string UnescapeForCSharp( string content )
	{
		Result<string> result = ParseStringLiteral( '\"', content );
		if( !result.IsSuccess )
			throw new Sys.FormatException( result.Error.Message );
		return result.Payload;
	}

	public static Sys.Exception NewFormatException( string typeName, string content )
	{
		const int maxLength = 20;
		string safeContent = SafeToString( content ).SafeSubstring( 0, maxLength );
		return new Sys.FormatException( $"Expected a value of type {typeName}, found {safeContent}" );
	}

	public static void ScribeStringLiteral( char quoteCharacter, Sys.ReadOnlySpan<char> instance, TextConsumer textConsumer )
	{
		//TODO: cover all escapes, see https://stackoverflow.com/a/323664/773113
		textConsumer.Write( new Sys.ReadOnlySpan<char>( in quoteCharacter ) );
		foreach( char c in instance )
			if( c == quoteCharacter )
				emitEscapedCharacter( textConsumer, c );
			else
				switch( c )
				{
					case '\t':
						emitEscapedCharacter( textConsumer, 't' );
						break;
					case '\r':
						emitEscapedCharacter( textConsumer, 'r' );
						break;
					case '\n':
						emitEscapedCharacter( textConsumer, 'n' );
						break;
					case '\\':
						emitEscapedCharacter( textConsumer, '\\' );
						break;
					default:
						emitOtherCharacter( textConsumer, c );
						break;
				}
		textConsumer.Write( new Sys.ReadOnlySpan<char>( in quoteCharacter ) );
		return;

		static void emitEscapedCharacter( TextConsumer textConsumer, char c )
		{
			Sys.Span<char> buffer = stackalloc char[2];
			buffer[0] = '\\';
			buffer[1] = c;
			textConsumer.Write( buffer );
		}

		static void emitOtherCharacter( TextConsumer textConsumer, char c )
		{
			if( IsPrintable( c ) )
				textConsumer.Write( new Sys.ReadOnlySpan<char>( in c ) );
			else
			{
				Sys.Span<char> buffer = stackalloc char[6];
				buffer[0] = '\\';
				buffer[1] = 'u';
				buffer[2] = digitFromNibble( c >> 12 & 0x0f );
				buffer[3] = digitFromNibble( c >> 8 & 0x0f );
				buffer[4] = digitFromNibble( c >> 4 & 0x0f );
				buffer[5] = digitFromNibble( c & 0x0f );
				textConsumer.Write( buffer );
			}
			return;

			static char digitFromNibble( int nibble )
			{
				Assert( nibble is >= 0 and < 16 );
				return (char)((nibble >= 10 ? 'a' - 10 : '0') + nibble);
			}
		}
	}

	public static Result<string> ParseStringLiteral( char quoteCharacter, Sys.ReadOnlySpan<char> charSpan )
	{
		int i = 0;
		if( i >= charSpan.Length || charSpan[i] != quoteCharacter )
			return new CustomError( $"expected an opening '{quoteCharacter}', found '{charSpan[i]}'" );
		i++;
		SysText.StringBuilder builder = new();
		while( true )
		{
			if( i >= charSpan.Length )
				return new CustomError( $"expected a closing '{quoteCharacter}'" );
			char c = charSpan[i++];
			if( c == '"' )
				break;
			if( c < 32 )
				return new CustomError( $"escape character in string literal ({c:x2})" );
			if( c == '\\' )
			{
				c = charSpan[i++];
				switch( c )
				{
					case '\r':
					case '\n':
						continue;
					case 't':
						c = '\t';
						break;
					case 'n':
						c = '\n';
						break;
					case 'r':
						c = '\r';
						break;
					case '\\':
					case '\'':
					case '\"':
						break;
					case 'x':
					{
						Result<int> result1 = readNibble( charSpan[i++] );
						if( !result1.IsSuccess )
							return result1.Error;
						Result<int> result2 = readNibble( charSpan[i++] );
						if( !result2.IsSuccess )
							return result2.Error;
						c = (char)(result1.Payload << 4 | result2.Payload);
						break;
					}
					case 'u':
					{
						Result<int> result1 = readNibble( charSpan[i++] );
						if( !result1.IsSuccess )
							return result1.Error;
						Result<int> result2 = readNibble( charSpan[i++] );
						if( !result2.IsSuccess )
							return result2.Error;
						Result<int> result3 = readNibble( charSpan[i++] );
						if( !result3.IsSuccess )
							return result3.Error;
						Result<int> result4 = readNibble( charSpan[i++] );
						if( !result4.IsSuccess )
							return result4.Error;
						c = (char)(result1.Payload << 12 | result2.Payload << 8 | result3.Payload << 4 | result4.Payload);
						break;
					}
					default:
						return new CustomError( $"expected a valid escape sequence, found '{c}'" );
				}

				static Result<int> readNibble( char c )
				{
					return c switch
					{
						>= '0' and <= '9' => c - '0',
						>= 'a' and <= 'f' => c - 'a' + 10,
						>= 'A' and <= 'F' => c - 'A' + 10,
						_ => new CustomError( $"expected a hex digit, found '{c}'" )
					};
				}
			}
			builder.Append( c );
		}
		if( i != charSpan.Length )
			return new CustomError( $"expected nothing, found '{charSpan[i..]}'" );
		return builder.ToString();
	}

	public static bool IsPrintable( char c )
	{
		// see https://www.johndcook.com/blog/2013/04/11/which-unicode-characters-can-you-depend-on/
		// see https://en.wikipedia.org/wiki/Windows-1252
		return (int)c switch
		{
			< 32 => false,
			< 127 => true,
			< 160 => false,
			173 => false,
			< 256 => true,
			0x0152 => true, // Œ
			0x0153 => true, // œ
			0x0160 => true, // Š
			0x0161 => true, // š
			0x0178 => true, // Ÿ
			0x017D => true, // Ž
			0x017E => true, // ž
			0x0192 => true, // ƒ
			0x02C6 => true, // ˆ
			0x02DC => true, // ˜
			0x2013 => true, // –
			0x2014 => true, // —
			0x2018 => true, // ‘
			0x2019 => true, // ’
			0x201A => true, // ‚
			0x201C => true, // “
			0x201D => true, // ”
			0x201E => true, // „
			0x2020 => true, // †
			0x2021 => true, // ‡
			0x2022 => true, // •
			0x2026 => true, // …
			0x2030 => true, // ‰
			0x2039 => true, // ‹
			0x203A => true, // ›
			0x20AC => true, // €
			0x2122 => true, // ™
			_ => false
		};
	}

	public static int RoundUpPowerOf2( int v )
	{
		//from http://graphics.stanford.edu/%7Eseander/bithacks.html#RoundUpPowerOf2, also in "Hacker's Delight"
		Assert( v < 0x40000000 ); //because the number 0x80000000 is not representable as a 32-bit signed integer.
		unchecked
		{
			v--;
			v |= v >> 1;
			v |= v >> 2;
			v |= v >> 4;
			v |= v >> 8;
			v |= v >> 16;
			v++;
		}
		return v;
	}

	// PROVENANCE: See https://stackoverflow.com/a/1987721/773113
	// this method will round and then append zeros if needed.
	// i.e. if you round .002 to two significant figures, the resulting number should be .0020.
	public static int ToString( Sys.Span<char> buffer, double value, int significantDigits )
	{
		SysGlob.NumberFormatInfo currentInfo = SysGlob.CultureInfo.InvariantCulture.NumberFormat;

		if( double.IsNaN( value ) )
			return copyFromString( buffer, currentInfo.NaNSymbol );

		if( double.IsPositiveInfinity( value ) )
			return copyFromString( buffer, currentInfo.PositiveInfinitySymbol );

		if( double.IsNegativeInfinity( value ) )
			return copyFromString( buffer, currentInfo.NegativeInfinitySymbol );

#if false
		(double roundedValue, int roundingPosition) = RoundSignificantDigits( value, significantDigits );

		// when rounding causes a cascading round affecting digits of greater significance, 
		// need to re-round to get a correct rounding position afterwards
		// this fixes a bug where rounding 9.96 to 2 figures yields 10.0 instead of 10
		(_, int newRoundingPosition) = RoundSignificantDigits( roundedValue, significantDigits );
		if( newRoundingPosition != roundingPosition )
			roundingPosition = newRoundingPosition;
#else
		(double roundedValue, double roundingPosition) = RoundSignificantDigits( value, significantDigits );
#endif

		string format = Math.Abs( roundingPosition ) > 9 ? "E" + (significantDigits - 1) : "F" + Math.Max( 0, roundingPosition );
		bool ok = roundedValue.TryFormat( buffer, out int charsWritten, format, currentInfo );
		Assert( ok );
		return charsWritten;

		static int copyFromString( Sys.Span<char> buffer, string source )
		{
			int length = Math.Min( buffer.Length, source.Length );
			MemoryExtensions.AsSpan( source )[..length].CopyTo( buffer );
			return length;
		}
	}

	public static string ToString( double value, int significantDigits )
	{
		Sys.Span<char> buffer = stackalloc char[32];
		int charsWritten = ToString( buffer, value, significantDigits );
		return new string( buffer[..charsWritten] );
	}

	public static double Round( double value, int significantDigits )
	{
		(double result, _) = RoundSignificantDigits( value, significantDigits );
		return result;
	}

	// Round a double value at a given number of significant digits.
	// The significantDigits parameter must be between 0 and 15, exclusive.
	public static (double value, int roundingPosition) RoundSignificantDigits( double value, int significantDigits, Sys.MidpointRounding midpointRounding = Sys.MidpointRounding.AwayFromZero )
	{
		Assert( significantDigits is >= 1 and <= 15 );

		if( value.NearlyEquals( 0d ) )
			return (0d, significantDigits - 1);

		if( double.IsNaN( value ) )
			return (double.NaN, 0);

		if( double.IsPositiveInfinity( value ) )
			return (double.PositiveInfinity, 0);

		if( double.IsNegativeInfinity( value ) )
			return (double.NegativeInfinity, 0);

		// The resulting rounding position will be negative for rounding at whole numbers, and positive for decimal places.
		int roundingPosition = significantDigits - 1 - (int)Math.Floor( Math.Log10( Math.Abs( value ) ) );

		// try to use a rounding position directly, if no scale is needed.
		// this is because the scale multiplication after the rounding can introduce error, although
		// this only happens when you're dealing with really tiny numbers, i.e 9.9e-14.
		if( roundingPosition is > 0 and < 16 )
			value = Math.Round( value, roundingPosition, midpointRounding );
		else
		{
			// Shouldn't get here unless we need to scale it.
			// Set the scaling value, for rounding whole numbers or decimals past 15 places
			double scale = Math.Pow( 10, Math.Ceiling( Math.Log10( Math.Abs( value ) ) ) );
			value /= scale;
			value = Math.Round( value, significantDigits, midpointRounding );
			value *= scale;
		}

		roundingPosition = significantDigits - 1 - (int)Math.Floor( Math.Log10( Math.Abs( value ) ) );
		return (value, roundingPosition);
	}

	public static T EnumFromByte<T>( byte byteValue ) where T : struct, Sys.Enum => SysCompiler.Unsafe.BitCast<byte, T>( byteValue );

	public static byte ByteFromEnum<T>( T enumValue ) where T : struct, Sys.Enum => SysCompiler.Unsafe.BitCast<T, byte>( enumValue );

	public static T EnumFromInt<T>( int intValue ) where T : struct, Sys.Enum => SysCompiler.Unsafe.BitCast<int, T>( intValue );

	public static int IntFromEnum<T>( T enumValue ) where T : unmanaged, Sys.Enum => SysCompiler.Unsafe.BitCast<T, int>( enumValue );

	///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// IReadOnlyList

	public static int BinarySearch<E, T>( IReadOnlyList<E> list, T element, Sys.Func<E, T> extractor, IComparer<T> comparer, bool skipDuplicates )
	{
		Assert( IsSortedAssertion( list, extractor, comparer, skipDuplicates, false ) );
		int low = 0;
		int hi = list.Count - 1;
		int median;
		while( true )
		{
			if( low > hi )
				return ~low;
			median = low + ((hi - low) >> 1);
			int num = compare( median );
			if( num < 0 )
				low = median + 1;
			else if( num > 0 )
				hi = median - 1;
			else
				break;
		}
		if( skipDuplicates )
			while( median > 0 && compare( median - 1 ) == 0 )
				median--;
		return median;

		int compare( int index )
		{
			T extractedElement = extractor.Invoke( list[index] );
			return comparer.Compare( extractedElement, element );
		}
	}

	public static int BinarySearch<E, T>( IReadOnlyList<E> list, T element, Sys.Func<E, T> extractor, Sys.Comparison<T> comparison, bool skipDuplicates ) //
		=> BinarySearch( list, element, extractor, comparerFromComparison( comparison ), skipDuplicates );

	public static int BinarySearch<E>( IReadOnlyList<E> list, E item, Sys.Comparison<E> comparison, bool skipDuplicates ) //
		=> BinarySearch( list, item, defaultExtractor, comparison, skipDuplicates );

	public static int BinarySearch<E>( IReadOnlyList<E> list, E item, IComparer<E> comparer, bool skipDuplicates ) //
		=> BinarySearch( list, item, defaultExtractor, comparer, skipDuplicates );

	static IComparer<T> comparerFromComparison<T>( Sys.Comparison<T> comparison )
	{
		if( True )
			return Comparer<T>.Create( comparison ); //this is built-in, but it does not seem to handle `null`. If null-handling is ever needed, use the code below.
		else
			return new ComparisonComparer<T>( comparison );
	}

	public static bool IsSortedAssertion<E, T>( IReadOnlyList<E> self, Sys.Func<E, T> extractor, IComparer<T> comparer, bool allowDuplicates, bool descending )
	{
		int n = sortedCount( self, extractor, comparer, allowDuplicates, descending );
		Assert( n == self.Count );
		return true;
	}

	///<summary>Returns the number of elements from the start of the enumerable that are sorted. Essentially, it finds
	///the index of the first out-of-order element.</summary>
	static int sortedCount<E, T>( IEnumerable<E> enumerable, Sys.Func<E, T> extractor, IComparer<T> comparer, //
			bool allowDuplicates = true, bool descending = false )
	{
		using( IEnumerator<E> enumerator = enumerable.GetEnumerator() )
		{
			if( !enumerator.MoveNext() )
				return 0;
			T left = extractor.Invoke( enumerator.Current );
			int i;
			for( i = 1; enumerator.MoveNext(); i++ )
			{
				T right = extractor.Invoke( enumerator.Current );
				int d = comparer.Compare( left, right );
				if( descending )
					d = -d;
				if( d >= 0 )
				{
					if( d > 0 )
						break;
					if( !allowDuplicates )
						break;
				}
				left = right;
			}
			return i;
		}
	}

	///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
	// Exception

	public static string BuildShortExceptionMessage( string prefix, Sys.Exception exception ) => GetShortExceptionMessageLines( prefix, exception ).MakeString( "; " );

	static string getShortExceptionMessage( string prefix, Sys.Exception exception )
	{
		return $"{prefix}: {exception.GetType().FullName}: {fixMessage( exception.Message )}{hResultMessage( exception )}";

		static string hResultMessage( Sys.Exception exception )
		{
			Sys.Exception? hResultException = SysInterop.Marshal.GetExceptionForHR( exception.HResult );
			if( hResultException == null )
				return "";
			return $" HResult 0x{exception.HResult:X8}: {hResultException.Message}";
		}
	}

	public static IEnumerable<string> GetShortExceptionMessageLines( string prefix, Sys.Exception exception )
	{
		MutableList<string> mutableLines = new();
		while( true )
		{
			string message = getShortExceptionMessage( prefix, exception );
			mutableLines.Add( message );
			if( exception.InnerException != null )
			{
				prefix = "Caused by";
				exception = exception.InnerException;
				continue;
			}
			break;
		}
		return mutableLines.AsEnumerable;
	}

	public static IEnumerable<string> BuildLongExceptionMessage( string prefix, Sys.Exception exception ) => BuildLongExceptionMessage( prefix, exception, Identity );

	public static IEnumerable<string> BuildLongExceptionMessage( string prefix, Sys.Exception exception, Sys.Func<string, string> sourceFileNameFixer )
	{
		MutableList<string> lines = new();
		recurse( prefix, lines, exception, sourceFileNameFixer );
		return lines;

		static void recurse( string prefix, MutableList<string> lines, Sys.Exception exception, Sys.Func<string, string> sourceFileNameFixer )
		{
			for( ; true; exception = exception.InnerException )
			{
				lines.Add( getShortExceptionMessage( prefix, exception ) );
				SysDiag.StackFrame[] stackFrames = new SysDiag.StackTrace( exception, true ).GetFrames();
				lines.AddRange( stackFrames.Select( stackFrame => stringFromStackFrame( stackFrame, sourceFileNameFixer ) ) );
				if( exception is Sys.AggregateException aggregateException )
				{
					Assert( exception.InnerException.ReferenceEquals( aggregateException.InnerExceptions[0] ) );
					foreach( Sys.Exception innerException in aggregateException.InnerExceptions )
						recurse( "Aggregates", lines, innerException, sourceFileNameFixer );
					break;
				}
				if( exception.InnerException == null )
					break;
				prefix = "Caused by";
			}
		}

		static string stringFromStackFrame( SysDiag.StackFrame stackFrame, Sys.Func<string, string> sourceFileNameFixer )
		{
			SysText.StringBuilder stringBuilder = new();
			stringBuilder.Append( "    " );
			string? sourceFileName = stackFrame.GetFileName();
			stringBuilder.Append( string.IsNullOrEmpty( sourceFileName ) ? "<unknown-source>: " : $"{sourceFileNameFixer.Invoke( sourceFileName )}({stackFrame.GetFileLineNumber()}): " );
			SysReflect.MethodBase? method = stackFrame.GetMethod();
			if( method != null )
			{
				stringBuilder.Append( "method " );
				Sys.Type? declaringType = method.DeclaringType;
				if( declaringType != null )
				{
					if( declaringType.Namespace != null )
						stringBuilder.Append( declaringType.Namespace ).Append( '.' );
					stringBuilder.Append( declaringType.Name ).Append( '.' );
				}
				stringBuilder.Append( method.Name );
				if( method is SysReflect.MethodInfo && method.IsGenericMethod )
					stringBuilder.Append( '<' ).Append( method.GetGenericArguments().Select( a => a.Name ).MakeString( "," ) ).Append( '>' );
				stringBuilder.Append( '(' ).Append( method.GetParameters().Select( p => p.ParameterType.Name + " " + p.Name ).MakeString( ", " ) ).Append( ')' );
			}
			return stringBuilder.ToString();
		}
	}

	static string fixMessage( string message )
	{
		message = message.Replace2( "|", "¦" );
		message = message.Replace2( "\r\n", " ¦ " );
		message = message.Replace2( "\r", " ¦ " );
		message = message.Replace2( "\n", " ¦ " );
		message = message.Replace2( "\t", "    " );
		return message;
	}

	public static void SwallowException( LogLevel logLevel, string operationName, Sys.Action procedure )
	{
		object? result = SwallowException<object?>( logLevel, operationName, () =>
		{
			procedure.Invoke();
			return null;
		} );
		Assert( result == null );
	}

	public static T SwallowException<T>( LogLevel logLevel, string operationName, Sys.Func<T> function )
	{
		try
		{
			return function.Invoke();
		}
		catch( Sys.Exception exception )
		{
			string message = GetShortExceptionMessageLines( $"{operationName} failed with ", exception ).MakeString( "; " );
			Log.MessageWithGivenLevel( logLevel, message );
			return default!;
		}
	}

	// PROVENANCE: From https://stackoverflow.com/a/44203452/773113, with a few improvements
	public static bool IsPrime( long number )
	{
		if( number <= 1 )
			return false;
		if( number is 2 or 3 or 5 )
			return true;
		if( number % 2 == 0 || number % 3 == 0 || number % 5 == 0 )
			return false;
		long boundary = (long)Math.Sqrt( number );
		for( long i = 6; i <= boundary; i += 6 )
			if( number % (i + 1) == 0 || number % (i + 5) == 0 )
				return false;
		return true;
	}

	// PROVENANCE: from Google Gemini
	public static int GetNearestPrime( int number )
	{
		if( number <= 2 )
			return 2;

		// Check the number itself and then expand outward
		for( int i = 0; ; i++ )
		{
			// Check smaller numbers first (arbitrary choice)
			if( IsPrime( number - i ) )
				return number - i;

			// Check larger numbers
			if( IsPrime( number + i ) )
				return number + i;
		}
	}
}

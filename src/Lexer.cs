using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace GosharpTemplate
{

    internal class Lexer
    {
        private readonly string text;
        private int start;
        private int current;
        private List<int> newlineIndicies;
        private List<string> errorData;
        private List<Token> tokens;

        public Lexer(string textInput)
        {
            text = textInput;
            newlineIndicies = new List<int>();
            errorData = new List<string>();
            var initialCapacity = Math.Min(Math.Max(text.Length / 32, 8), 1024);
            tokens = new List<Token>(initialCapacity);
        }

        internal List<Token> Lex()
        {
            start = 0;
            current = 0;
            errorData.Clear();
            newlineIndicies.Clear();
            tokens.Clear();

            // consume everything as html until end or '{{'
            while (true)
            {
                if (IsAtEnd())
                {
                    if (CurrentLength() > 0)
                        tokens.Add(MakeToken(TokenKind.Html, start, current));
                    tokens.Add(MakeToken(TokenKind.Eof));
                    return tokens;
                }
                if (IsAtOpenBraceDouble())
                {
                    // Tokenize everyting before '{{' as html
                    if (CurrentLength() > 0)
                        tokens.Add(MakeToken(TokenKind.Html, start, current));
                    start = current;
                    // Advance over opening bracket
                    Advance();
                    Advance();
                    tokens.Add(MakeToken(TokenKind.OpenBraceDouble));
                    // Tokenize from '{{' to '}}'
                    LexTemplateExpression();
                    start = current;
                    if (IsAtEnd())
                    {
                        tokens.Add(MakeToken(TokenKind.Eof));
                        return tokens;
                    }
                    continue;
                }
                var c = Advance();
                if (c == '\n') newlineIndicies.Add(current - 1);
            }
        }

        // tokenize inside of {{ }}
        private void LexTemplateExpression()
        {
            for (int i = 0; i < text.Length; i++)
            {
                SkipWhitespace();
                start = current;
                if (IsAtEnd())
                {
                    tokens.Add(ErrorToken("Unterminated '{{ }}'"));
                    return;
                }

                if (IsAtClosingBraceDouble())
                {
                    Advance();
                    Advance();
                    tokens.Add(MakeToken(TokenKind.ClosingBraceDouble));
                    return;
                }
                var c = Advance();

                if (char.IsLetter(c) || c == '_')
                {
                    tokens.Add(CreateIdentifier());
                    continue;
                }
                if (c >= '0' && c <= '9')
                {
                    tokens.Add(CreateNumber());
                    continue;
                }
                if (c == '[')
                {
                    tokens.Add(MakeToken(TokenKind.OpenBracket));
                    continue;
                }
                if (c == ']')
                {
                    tokens.Add(MakeToken(TokenKind.CloseBracket));
                    continue;
                }
                if (c == '-')
                {
                    if (Peek() >= '0' && Peek() <= '9')
                    {
                        tokens.Add(CreateNumber());
                        continue;
                    }
                    tokens.Add(MakeToken(TokenKind.Dash));
                    continue;
                }
                if (c == '.')
                {
                    tokens.Add(MakeToken(TokenKind.Dot));
                    continue;
                }
                if (c == '"')
                {
                    var stringToken = CreateString();
                    tokens.Add(stringToken);
                    if (stringToken.Kind == TokenKind.String) continue;
                    else return;
                }
                if (IsAtStartComment())
                {
                    tokens.Add(CreateComment());
                    continue;
                }
                if (c == '\n')
                {
                    tokens.Add(ErrorToken("Unterminated '{{ }}'"));
                    newlineIndicies.Add(current - 1);
                    return;
                }
                tokens.Add(ErrorToken($"'{c}' is not valid inside '{{{{ ... }}}}'"));
            }
        }

        private Token CreateIdentifier()
        {
            while (char.IsLetterOrDigit(Peek()) || Peek() == '_')
                Advance();

            var identType = IdentifierType();
            return MakeToken(identType);
        }

        private Token CreateNumber()
        {
            while (Peek() >= '0' && Peek() <= '9')
                Advance();

            if (Peek() == '.' && current + 1 < text.Length && text[current + 1] >= '0' && text[current + 1] <= '9')
            {
                Advance(); // '.'
                while (Peek() >= '0' && Peek() <= '9')
                    Advance();
                return MakeToken(TokenKind.Float);
            }

            return MakeToken(TokenKind.Number);
        }

        private TokenKind IdentifierType()
        {
            var identifier = text.Substring(start, current - start);
            switch (identifier)
            {
                case "define":
                    return TokenKind.KeywordDefine;
                case "block":
                    return TokenKind.KeywordBlock;
                case "with":
                    return TokenKind.KeywordWith;
                case "template":
                    return TokenKind.KeywordTemplate;
                case "end":
                    return TokenKind.KeywordEnd;
                case "if":
                    return TokenKind.KeywordIf;
                case "else":
                    return TokenKind.KeywordElse;
                case "range":
                    return TokenKind.KeywordRange;
                case "break":
                    return TokenKind.KeywordBreak;
                case "continue":
                    return TokenKind.KeywordContinue;
                case "true":
                    return TokenKind.KeywordTrue;
                case "false":
                    return TokenKind.KeywordFalse;
                case "null":
                case "nil":
                    return TokenKind.KeywordNull;
                default:
                    return TokenKind.Ident;
            }
        }

        internal string GetErrorData(int index)
        {
            return errorData[index];
        }

        internal int GetLine(int index)
        {
            if (newlineIndicies.Count == 0) return 1;
            var i = 0;
            for (i = 0; i < newlineIndicies.Count; i++)
            {
                if (index <= newlineIndicies[i]) return i + 1;
            }
            return i + 1;
        }

        internal int GetColumn(int index)
        {
            if (newlineIndicies.Count == 0)
                return index + 1;
            for (int i = 0; i < newlineIndicies.Count; i++)
            {
                if (newlineIndicies[i] >= index)
                {
                    if (i == 0) return index + 1;
                    return index - newlineIndicies[i - 1];
                }
            }
            return index - newlineIndicies[newlineIndicies.Count - 1];
        }

        internal string GetText(Token token)
        {
            return text.Substring(token.Start, token.Length);
        }

        internal string GetTextFromStringToken(Token token)
        {
            Debug.Assert(token.Kind == TokenKind.String,
                "Expected string token");
            var innerStart = token.Start + 1;
            var innerLen = token.Length - 2;
            var backslashIdx = text.IndexOf('\\', innerStart, innerLen);
            if (backslashIdx < 0)
                return text.Substring(innerStart, innerLen);

            var sb = new StringBuilder(innerLen);
            var end = innerStart + innerLen;
            for (var i = innerStart; i < end; i++)
            {
                var c = text[i];
                if (c == '\\' && i + 1 < end)
                {
                    var next = text[++i];
                    switch (next)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case '\'': sb.Append('\''); break;
                        case '0': sb.Append('\0'); break;
                        default:
                            sb.Append('\\');
                            sb.Append(next);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
        private Token CreateString()
        {
            while (Peek() != '"' && !IsAtEnd())
            {
                if (Peek() == '\\')
                {
                    Advance();
                    if (IsAtEnd())
                        return ErrorToken("Unterminated string.");
                    if (Peek() == '\n')
                    {
                        newlineIndicies.Add(current);
                        Advance();
                        return ErrorToken("Unterminated string.");
                    }
                    Advance();
                    continue;
                }
                if (Peek() == '\n')
                {
                    newlineIndicies.Add(current);
                    Advance();
                    return ErrorToken("Unterminated string.");
                }
                Advance();
            }
            if (IsAtEnd()) return ErrorToken("Unterminated string.");
            // closing quote
            Advance();
            return MakeToken(TokenKind.String);
        }

        private Token CreateComment()
        {
            // Skip the opening '*' so "/*/" is not read as "/*" + "*/"
            Advance();
            while (!IsAtStopComment() && !IsAtEnd())
            {
                if (Peek() == '\n')
                {
                    newlineIndicies.Add(current);
                }
                Advance();
            }
            if (IsAtEnd()) return ErrorToken("Unterminated Comment.");
            Advance();
            Advance();
            return MakeToken(TokenKind.Comment);
        }



        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int CurrentLength()
        {
            return current - start;
        }

        private Token MakeToken(TokenKind kind)
        {
            var token = new Token()
            {
                Kind = kind,
                Start = start,
                DataIdx = -1,
                Length = current - start
            };
            return token;
        }

        private Token MakeToken(TokenKind kind, int from, int to)
        {
            var token = new Token()
            {
                Kind = kind,
                Start = from,
                DataIdx = -1,
                Length = to - from
            };
            return token;
        }

        private Token ErrorToken(string errorMessage)
        {
            var length = current - start;
            var line = GetLine(start);
            var fromCol = GetColumn(start);
            var toCol = length > 0 ? fromCol + (length - 1) : fromCol;
            var extraDataIndex = errorData.Count;
            errorData.Add($"{line} {fromCol}-{toCol} error: {errorMessage}");
            var token = new Token()
            {
                Kind = TokenKind.Error,
                Start = start,
                DataIdx = extraDataIndex,
                Length = length
            };
            return token;
        }


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsAtOpenBraceDouble()
        {
            if (current + 1 >= text.Length) return false;
            if (Nth(0) == '{' && Nth(1) == '{') return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsAtClosingBraceDouble()
        {
            if (current + 1 >= text.Length) return false;
            if (Nth(0) == '}' && Nth(1) == '}') return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsAtStartComment()
        {
            if (current >= text.Length) return false;
            if (Nth(-1) == '/' && Nth(0) == '*') return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsAtStopComment()
        {
            if (current + 1 >= text.Length) return false;
            if (Nth(0) == '*' && Nth(1) == '/') return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsAtEnd()
        {
            return current >= text.Length;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private char Peek()
        {
            return IsAtEnd() ? '\0' : text[current];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private char Nth(int n)
        {
            return current + n < text.Length ?
                text[current + n]
                : text[text.Length - 1];
        }

        private void SkipWhitespace()
        {
            while (Peek() == ' ' || Peek() == '\r' || Peek() == '\t')
            {
                Advance();
            }
        }

        private char Advance()
        {
            current++;
            return text[current - 1];
        }

    }

    internal struct Token
    {
        internal int Start;
        internal int Length;
        internal int DataIdx;
        internal TokenKind Kind;

        public override readonly string ToString()
        {
            return $"Token: {Enum.GetName(typeof(TokenKind), Kind)}";
        }
    }

    internal enum TokenKind
    {
        OpenBraceDouble,
        ClosingBraceDouble,
        OpenBracket,
        CloseBracket,
        Dot,
        Ident,
        Number,
        Float,
        Html,
        String,
        Comment,
        Error,
        Eof,
        Dash,
        KeywordDefine,
        KeywordBlock,
        KeywordWith,
        KeywordIf,
        KeywordElse,
        KeywordTemplate,
        KeywordEnd,
        KeywordRange,
        KeywordBreak,
        KeywordContinue,
        KeywordTrue,
        KeywordFalse,
        KeywordNull,
    }

}

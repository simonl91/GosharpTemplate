using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GosharpTemplate.Generators
{
    internal sealed class TemplateParseErrorInfo
    {
        public string TemplateName { get; }
        public int Line { get; }
        public int Column { get; }
        public string Message { get; }

        public TemplateParseErrorInfo(string templateName, int line, int column, string message)
        {
            TemplateName = templateName;
            Line = line;
            Column = column;
            Message = message;
        }
    }

    internal sealed class ParsedTemplateSet
    {
        public Dictionary<string, List<AstNode>> Templates { get; } = new Dictionary<string, List<AstNode>>(StringComparer.Ordinal);
    }

    internal abstract class AstNode
    {
        public string SourceName { get; }
        public int Line { get; }
        public int Column { get; }

        protected AstNode(string sourceName, int line, int column)
        {
            SourceName = sourceName;
            Line = line;
            Column = column;
        }
    }

    internal sealed class HtmlAstNode : AstNode
    {
        public string Text { get; }
        public HtmlAstNode(string sourceName, int line, int column, string text) : base(sourceName, line, column) => Text = text;
    }

    internal sealed class ExprAstNode : AstNode
    {
        public AstExpr Expr { get; }
        public ExprAstNode(string sourceName, int line, int column, AstExpr expr) : base(sourceName, line, column) => Expr = expr;
    }

    internal sealed class IfAstNode : AstNode
    {
        public AstExpr Condition { get; }
        public List<AstNode> TrueBranch { get; } = new List<AstNode>();
        public List<AstNode> FalseBranch { get; } = new List<AstNode>();
        public IfAstNode(string sourceName, int line, int column, AstExpr condition) : base(sourceName, line, column) => Condition = condition;
    }

    internal sealed class WithAstNode : AstNode
    {
        public AstExpr Target { get; }
        public List<AstNode> TrueBranch { get; } = new List<AstNode>();
        public List<AstNode> FalseBranch { get; } = new List<AstNode>();
        public WithAstNode(string sourceName, int line, int column, AstExpr target) : base(sourceName, line, column) => Target = target;
    }

    internal sealed class RangeAstNode : AstNode
    {
        public AstExpr Sequence { get; }
        public List<AstNode> Body { get; } = new List<AstNode>();
        public List<AstNode> ElseBranch { get; } = new List<AstNode>();
        public RangeAstNode(string sourceName, int line, int column, AstExpr sequence) : base(sourceName, line, column) => Sequence = sequence;
    }

    internal sealed class BreakAstNode : AstNode
    {
        public BreakAstNode(string sourceName, int line, int column) : base(sourceName, line, column) { }
    }

    internal sealed class ContinueAstNode : AstNode
    {
        public ContinueAstNode(string sourceName, int line, int column) : base(sourceName, line, column) { }
    }

    internal sealed class BlockAstNode : AstNode
    {
        public string Name { get; }
        public AstExpr DataExpr { get; }
        public BlockAstNode(string sourceName, int line, int column, string name, AstExpr dataExpr) : base(sourceName, line, column)
        {
            Name = name;
            DataExpr = dataExpr;
        }
    }

    internal sealed class TemplateCallAstNode : AstNode
    {
        public string Name { get; }
        public AstExpr? DataExpr { get; }
        public TemplateCallAstNode(string sourceName, int line, int column, string name, AstExpr? dataExpr) : base(sourceName, line, column)
        {
            Name = name;
            DataExpr = dataExpr;
        }
    }

    internal readonly struct AstPathSegment
    {
        public string? MemberName { get; }
        public int Index { get; }
        public bool IsIndex => MemberName == null;

        private AstPathSegment(string? memberName, int index)
        {
            MemberName = memberName;
            Index = index;
        }

        public static AstPathSegment ForMember(string name) => new AstPathSegment(name, -1);
        public static AstPathSegment ForIndex(int index) => new AstPathSegment(null, index);
    }

    internal sealed class AstPath
    {
        public static readonly AstPath Root = new AstPath(".", Array.Empty<AstPathSegment>());

        public string RawPath { get; }
        public AstPathSegment[] Segments { get; }
        public bool IsRoot => Segments.Length == 0;

        public AstPath(string rawPath, AstPathSegment[] segments)
        {
            RawPath = rawPath;
            Segments = segments;
        }
    }

    internal sealed class AstFuncArg
    {
        public AstPath? Path { get; }
        public object? Literal { get; }
        public bool IsPath => Path != null;

        private AstFuncArg(AstPath? path, object? literal)
        {
            Path = path;
            Literal = literal;
        }

        public static AstFuncArg ForPath(AstPath path) => new AstFuncArg(path, null);
        public static AstFuncArg ForLiteral(object? value) => new AstFuncArg(null, value);
    }

    internal sealed class AstFuncCall
    {
        public string FuncName { get; }
        public AstFuncArg[] Args { get; }

        public AstFuncCall(string funcName, AstFuncArg[] args)
        {
            FuncName = funcName;
            Args = args;
        }
    }

    internal sealed class AstExpr
    {
        public AstPath? Path { get; }
        public AstFuncCall? FuncCall { get; }
        public bool IsFuncCall => FuncCall != null;
        public string DisplayName => FuncCall != null ? FuncCall.FuncName : Path!.RawPath;

        private AstExpr(AstPath? path, AstFuncCall? funcCall)
        {
            Path = path;
            FuncCall = funcCall;
        }

        public static AstExpr ForPath(AstPath path) => new AstExpr(path, null);
        public static AstExpr ForFuncCall(AstFuncCall call) => new AstExpr(null, call);
    }

    internal sealed class TemplateAstParser
    {
        private const int MaxParseDepth = 256;
        private static readonly char[] GoWhitespaceChars = { ' ', '\t', '\r', '\n' };

        private readonly ParsedTemplateSet result = new ParsedTemplateSet();
        private Lexer lexer = null!;
        private List<Token> tokens = null!;
        private int pos;
        private int parseDepth;
        private int rangeDepth;
        private string rootName = string.Empty;

        private sealed class ParseAbortException : Exception
        {
            public TemplateParseErrorInfo Error { get; }
            public ParseAbortException(TemplateParseErrorInfo error) : base(error.Message) => Error = error;
        }

        public static bool TryParse(
            IReadOnlyList<(string Name, string Content)> sources,
            out ParsedTemplateSet? parsed,
            out TemplateParseErrorInfo? error)
        {
            var parser = new TemplateAstParser();
            try
            {
                for (var i = 0; i < sources.Count; i++)
                {
                    parser.ParseSingle(sources[i].Name, sources[i].Content);
                }
                parsed = parser.result;
                error = null;
                return true;
            }
            catch (ParseAbortException ex)
            {
                parsed = null;
                error = ex.Error;
                return false;
            }
        }

        private void ParseSingle(string name, string content)
        {
            rootName = name;
            pos = 0;
            parseDepth = 0;
            rangeDepth = 0;
            lexer = new Lexer(content);
            tokens = lexer.Lex();

            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Kind == TokenKind.Error)
                {
                    var tok = tokens[i];
                    var line = lexer.GetLine(tok.Start);
                    var col = lexer.GetColumn(tok.Start);
                    throw new ParseAbortException(new TemplateParseErrorInfo(rootName, line, col, lexer.GetErrorData(tok.DataIdx)));
                }
            }

            var rootBody = new List<AstNode>();
            result.Templates[rootName] = rootBody;
            ParseChildren(rootBody, null, isRoot: true, canElse: false, ownerTokenPos: 0, ownerKindName: "Root");
        }

        private ParseAbortException Error(string message) => ErrorAt(pos, message);

        private ParseAbortException ErrorAt(int tokenPos, string message)
        {
            if (tokens.Count == 0)
                return new ParseAbortException(new TemplateParseErrorInfo(rootName, 1, 1, message));
            var clamped = tokenPos < 0 ? 0 : (tokenPos >= tokens.Count ? tokens.Count - 1 : tokenPos);
            var tok = tokens[clamped];
            return new ParseAbortException(new TemplateParseErrorInfo(rootName, lexer.GetLine(tok.Start), lexer.GetColumn(tok.Start), message));
        }

        private (int Line, int Col) LocationAt(int tokenPos)
        {
            var clamped = tokenPos < 0 ? 0 : (tokenPos >= tokens.Count ? tokens.Count - 1 : tokenPos);
            var tok = tokens[clamped];
            return (lexer.GetLine(tok.Start), lexer.GetColumn(tok.Start));
        }

        private void ParseChildren(
            List<AstNode> primary,
            List<AstNode>? elseBranch,
            bool isRoot,
            bool canElse,
            int ownerTokenPos,
            string ownerKindName)
        {
            if (!isRoot)
            {
                parseDepth++;
                if (parseDepth > MaxParseDepth)
                    throw ErrorAt(ownerTokenPos, $"maximum nesting depth ({MaxParseDepth}) exceeded");
            }

            var savedRangeDepth = rangeDepth;
            if (ownerKindName == "Range")
                rangeDepth++;
            else if (ownerKindName == "Define" || ownerKindName == "Block")
                rangeDepth = 0;

            try
            {
                var target = primary;
                var elseAllowed = canElse;

                for (var guard = 0; guard < tokens.Count; guard++)
                {
                    switch (Nth(0))
                    {
                        case TokenKind.Html:
                            {
                                var html = lexer.GetText(tokens[pos]);
                                if (pos - 2 >= 0 && tokens[pos - 2].Kind == TokenKind.Dash)
                                    html = html.TrimStart(GoWhitespaceChars);
                                if (pos + 2 < tokens.Count && tokens[pos + 2].Kind == TokenKind.Dash)
                                    html = html.TrimEnd(GoWhitespaceChars);
                                var (line, col) = LocationAt(pos);
                                if (html.Length > 0)
                                    target.Add(new HtmlAstNode(rootName, line, col, html));
                                Advance();
                            }
                            break;
                        case TokenKind.OpenBraceDouble:
                            var actionKind = ParseAction(target, out var actionTokenPos);
                            if (actionKind == ActionResult.End)
                            {
                                if (isRoot)
                                    throw ErrorAt(actionTokenPos, "unexpected {{end}}");
                                return;
                            }
                            if (actionKind == ActionResult.Else)
                            {
                                if (!elseAllowed || elseBranch == null)
                                    throw ErrorAt(actionTokenPos, $"unexpected {{{{else}}}} in {ownerKindName}");
                                elseAllowed = false;
                                if (ownerKindName == "Range")
                                    rangeDepth = savedRangeDepth;
                                target = elseBranch;
                            }
                            else if (actionKind == ActionResult.ElseIf)
                            {
                                if (ownerKindName != "If" || !elseAllowed || elseBranch == null)
                                    throw ErrorAt(actionTokenPos, $"unexpected {{{{else if}}}} in {ownerKindName}");
                                elseAllowed = false;
                                elseBranch.Add(ParseIf());
                                return;
                            }
                            else if (actionKind == ActionResult.ElseWith)
                            {
                                if (ownerKindName != "With" || !elseAllowed || elseBranch == null)
                                    throw ErrorAt(actionTokenPos, $"unexpected {{{{else with}}}} in {ownerKindName}");
                                elseAllowed = false;
                                elseBranch.Add(ParseWith());
                                return;
                            }
                            break;
                        case TokenKind.Eof:
                            if (!isRoot)
                                throw ErrorAt(ownerTokenPos, $"missing {{{{end}}}} for {ownerKindName}");
                            return;
                        default:
                            throw Error($"Unexpected token {Nth(0)}, expected Html or '{{{{'");
                    }
                }
            }
            finally
            {
                rangeDepth = savedRangeDepth;
                if (!isRoot)
                    parseDepth--;
            }
        }

        private enum ActionResult
        {
            Normal,
            Else,
            ElseIf,
            ElseWith,
            End
        }

        private IfAstNode ParseIf()
        {
            var start = pos;
            var (line, col) = LocationAt(start);
            Expect(TokenKind.KeywordIf);
            var expr = ParseValueExpr();
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            var node = new IfAstNode(rootName, line, col, expr);
            ParseChildren(node.TrueBranch, node.FalseBranch, isRoot: false, canElse: true, start, "If");
            return node;
        }

        private WithAstNode ParseWith()
        {
            var start = pos;
            var (line, col) = LocationAt(start);
            Expect(TokenKind.KeywordWith);
            var expr = ParseValueExpr();
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            var node = new WithAstNode(rootName, line, col, expr);
            ParseChildren(node.TrueBranch, node.FalseBranch, isRoot: false, canElse: true, start, "With");
            return node;
        }

        private ActionResult ParseAction(List<AstNode> target, out int actionPos)
        {
            Expect(TokenKind.OpenBraceDouble);
            Eat(TokenKind.Dash);
            actionPos = pos;

            switch (Nth(0))
            {
                case TokenKind.Comment:
                    Expect(TokenKind.Comment);
                    Eat(TokenKind.Dash);
                    Expect(TokenKind.ClosingBraceDouble);
                    return ActionResult.Normal;

                case TokenKind.KeywordEnd:
                    Expect(TokenKind.KeywordEnd);
                    Eat(TokenKind.Dash);
                    Expect(TokenKind.ClosingBraceDouble);
                    return ActionResult.End;

                case TokenKind.KeywordElse:
                    Expect(TokenKind.KeywordElse);
                    if (At(TokenKind.KeywordIf))
                        return ActionResult.ElseIf;
                    if (At(TokenKind.KeywordWith))
                        return ActionResult.ElseWith;
                    Eat(TokenKind.Dash);
                    Expect(TokenKind.ClosingBraceDouble);
                    return ActionResult.Else;

                case TokenKind.KeywordIf:
                    target.Add(ParseIf());
                    return ActionResult.Normal;

                case TokenKind.KeywordWith:
                    target.Add(ParseWith());
                    return ActionResult.Normal;

                case TokenKind.KeywordRange:
                    {
                        var start = pos;
                        var (line, col) = LocationAt(start);
                        Expect(TokenKind.KeywordRange);
                        var expr = ParseValueExpr();
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        var node = new RangeAstNode(rootName, line, col, expr);
                        ParseChildren(node.Body, node.ElseBranch, isRoot: false, canElse: true, start, "Range");
                        target.Add(node);
                        return ActionResult.Normal;
                    }

                case TokenKind.KeywordBreak:
                    {
                        var start = pos;
                        if (rangeDepth <= 0)
                            throw ErrorAt(start, "{{break}} is only valid inside {{range}}");
                        var (line, col) = LocationAt(start);
                        Expect(TokenKind.KeywordBreak);
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        target.Add(new BreakAstNode(rootName, line, col));
                        return ActionResult.Normal;
                    }

                case TokenKind.KeywordContinue:
                    {
                        var start = pos;
                        if (rangeDepth <= 0)
                            throw ErrorAt(start, "{{continue}} is only valid inside {{range}}");
                        var (line, col) = LocationAt(start);
                        Expect(TokenKind.KeywordContinue);
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        target.Add(new ContinueAstNode(rootName, line, col));
                        return ActionResult.Normal;
                    }

                case TokenKind.KeywordDefine:
                    {
                        var start = pos;
                        Expect(TokenKind.KeywordDefine);
                        var strTok = ExpectToken(TokenKind.String);
                        var defName = lexer.GetTextFromStringToken(strTok);
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        var body = new List<AstNode>();
                        result.Templates[defName] = body;
                        ParseChildren(body, null, isRoot: false, canElse: false, start, "Define");
                        return ActionResult.Normal;
                    }

                case TokenKind.KeywordBlock:
                    {
                        var start = pos;
                        var (line, col) = LocationAt(start);
                        Expect(TokenKind.KeywordBlock);
                        var strTok = ExpectToken(TokenKind.String);
                        var blockName = lexer.GetTextFromStringToken(strTok);
                        var dataExpr = AstExpr.ForPath(AstPath.Root);
                        if (At(TokenKind.Dot) || At(TokenKind.Ident))
                            dataExpr = ParseValueExpr();
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        var body = new List<AstNode>();
                        result.Templates[blockName] = body;
                        ParseChildren(body, null, isRoot: false, canElse: false, start, "Block");
                        target.Add(new BlockAstNode(rootName, line, col, blockName, dataExpr));
                        return ActionResult.Normal;
                    }

                case TokenKind.KeywordTemplate:
                    {
                        var start = pos;
                        var (line, col) = LocationAt(start);
                        Expect(TokenKind.KeywordTemplate);
                        var strTok = ExpectToken(TokenKind.String);
                        var tplName = lexer.GetTextFromStringToken(strTok);
                        AstExpr? dataExpr = null;
                        if (At(TokenKind.Dot) || At(TokenKind.Ident))
                            dataExpr = ParseValueExpr();
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        target.Add(new TemplateCallAstNode(rootName, line, col, tplName, dataExpr));
                        return ActionResult.Normal;
                    }

                case TokenKind.Dot:
                    {
                        var (line, col) = LocationAt(pos);
                        var path = ParsePath();
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        target.Add(new ExprAstNode(rootName, line, col, AstExpr.ForPath(path)));
                        return ActionResult.Normal;
                    }

                case TokenKind.Ident:
                    {
                        var (line, col) = LocationAt(pos);
                        var call = ParseFuncCall();
                        Eat(TokenKind.Dash);
                        Expect(TokenKind.ClosingBraceDouble);
                        target.Add(new ExprAstNode(rootName, line, col, AstExpr.ForFuncCall(call)));
                        return ActionResult.Normal;
                    }

                default:
                    throw Error("not a valid expression");
            }
        }

        private AstExpr ParseValueExpr()
        {
            if (At(TokenKind.Dot))
                return AstExpr.ForPath(ParsePath());
            if (At(TokenKind.Ident))
                return AstExpr.ForFuncCall(ParseFuncCall());
            throw Error("expected '.' or function name");
        }

        private AstFuncCall ParseFuncCall()
        {
            var nameToken = ExpectToken(TokenKind.Ident);
            var funcName = lexer.GetText(nameToken);
            var args = new List<AstFuncArg>();

            while (!At(TokenKind.Dash) && !At(TokenKind.ClosingBraceDouble) && !At(TokenKind.Eof))
            {
                switch (Nth(0))
                {
                    case TokenKind.Dot:
                        args.Add(AstFuncArg.ForPath(ParsePath()));
                        break;
                    case TokenKind.String:
                        var strTok = ExpectToken(TokenKind.String);
                        args.Add(AstFuncArg.ForLiteral(lexer.GetTextFromStringToken(strTok)));
                        break;
                    case TokenKind.Number:
                        var numPos = pos;
                        var numTok = ExpectToken(TokenKind.Number);
                        var numText = lexer.GetText(numTok);
                        if (int.TryParse(numText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var intVal))
                            args.Add(AstFuncArg.ForLiteral(intVal));
                        else if (long.TryParse(numText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var longVal))
                            args.Add(AstFuncArg.ForLiteral(longVal));
                        else
                            throw ErrorAt(numPos, $"'{numText}' is not a valid integer literal");
                        break;
                    case TokenKind.Float:
                        var fltPos = pos;
                        var fltTok = ExpectToken(TokenKind.Float);
                        var fltText = lexer.GetText(fltTok);
                        if (!double.TryParse(fltText, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblVal))
                            throw ErrorAt(fltPos, $"'{fltText}' is not a valid floating-point literal");
                        args.Add(AstFuncArg.ForLiteral(dblVal));
                        break;
                    case TokenKind.KeywordTrue:
                        Advance();
                        args.Add(AstFuncArg.ForLiteral(true));
                        break;
                    case TokenKind.KeywordFalse:
                        Advance();
                        args.Add(AstFuncArg.ForLiteral(false));
                        break;
                    case TokenKind.KeywordNull:
                        Advance();
                        args.Add(AstFuncArg.ForLiteral(null));
                        break;
                    default:
                        throw Error($"unexpected token '{Nth(0)}' in arguments to function '{funcName}'");
                }
            }

            return new AstFuncCall(funcName, args.ToArray());
        }

        private static bool IsFieldNameToken(TokenKind kind)
        {
            switch (kind)
            {
                case TokenKind.Ident:
                case TokenKind.KeywordDefine:
                case TokenKind.KeywordBlock:
                case TokenKind.KeywordWith:
                case TokenKind.KeywordIf:
                case TokenKind.KeywordElse:
                case TokenKind.KeywordTemplate:
                case TokenKind.KeywordEnd:
                case TokenKind.KeywordRange:
                case TokenKind.KeywordBreak:
                case TokenKind.KeywordContinue:
                case TokenKind.KeywordTrue:
                case TokenKind.KeywordFalse:
                case TokenKind.KeywordNull:
                    return true;
                default:
                    return false;
            }
        }

        private bool IsNextTokenAdjacent(int previousEnd) =>
            pos < tokens.Count && tokens[pos].Start == previousEnd;

        private AstPath ParsePath()
        {
            var dotToken = ExpectToken(TokenKind.Dot);
            var prevEnd = dotToken.Start + dotToken.Length;
            var segments = new List<AstPathSegment>();
            var sb = new StringBuilder();
            sb.Append('.');

            void ParseIndexSuffixes()
            {
                while (At(TokenKind.OpenBracket) && IsNextTokenAdjacent(prevEnd))
                {
                    Advance();
                    var indexPos = pos;
                    if (!At(TokenKind.Number))
                        throw ErrorAt(indexPos, "expected non-negative integer index inside '[...]'");
                    var numTok = ExpectToken(TokenKind.Number);
                    var indexText = lexer.GetText(numTok);
                    if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out var idx))
                        throw ErrorAt(indexPos, $"'{indexText}' is not a valid index");
                    var closeTok = ExpectToken(TokenKind.CloseBracket);
                    prevEnd = closeTok.Start + closeTok.Length;
                    segments.Add(AstPathSegment.ForIndex(idx));
                    sb.Append('[').Append(indexText).Append(']');
                }
            }

            if (At(TokenKind.OpenBracket) && IsNextTokenAdjacent(prevEnd))
            {
                ParseIndexSuffixes();
            }
            else if (IsFieldNameToken(Nth(0)) && IsNextTokenAdjacent(prevEnd))
            {
                var fieldTok = tokens[pos];
                var fieldName = lexer.GetText(fieldTok);
                Advance();
                prevEnd = fieldTok.Start + fieldTok.Length;
                segments.Add(AstPathSegment.ForMember(fieldName));
                sb.Append(fieldName);
                ParseIndexSuffixes();
            }
            else if (At(TokenKind.Dot) && IsNextTokenAdjacent(prevEnd))
            {
                throw Error("unexpected '.' in identifier");
            }

            while (At(TokenKind.Dot) && IsNextTokenAdjacent(prevEnd))
            {
                var sepTok = ExpectToken(TokenKind.Dot);
                prevEnd = sepTok.Start + sepTok.Length;
                if (!IsFieldNameToken(Nth(0)) || !IsNextTokenAdjacent(prevEnd))
                    throw Error("expected identifier after '.'");
                var fieldTok = tokens[pos];
                var fieldName = lexer.GetText(fieldTok);
                Advance();
                prevEnd = fieldTok.Start + fieldTok.Length;
                segments.Add(AstPathSegment.ForMember(fieldName));
                sb.Append('.').Append(fieldName);
                ParseIndexSuffixes();
            }

            return new AstPath(sb.ToString(), segments.ToArray());
        }

        private void Advance() => pos++;
        private TokenKind Nth(int lookahead) => pos + lookahead >= tokens.Count ? TokenKind.Eof : tokens[pos + lookahead].Kind;
        private bool At(TokenKind kind) => Nth(0) == kind;
        private bool Eat(TokenKind kind)
        {
            if (At(kind)) { Advance(); return true; }
            return false;
        }
        private void Expect(TokenKind kind)
        {
            if (!Eat(kind))
                throw Error($"expected '{kind}' got '{Nth(0)}'");
        }
        private Token ExpectToken(TokenKind kind)
        {
            if (Eat(kind))
                return tokens[pos - 1];
            throw Error($"expected '{kind}' got '{Nth(0)}'");
        }
    }
}

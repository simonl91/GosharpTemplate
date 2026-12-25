using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;

namespace GosharpTemplate
{
    using Nodes = List<Node>;

    internal interface ITemplateOutput
    {
        void Write(string value);
        void Write(ReadOnlySpan<char> value);
    }

    internal struct StringBuilderOutput : ITemplateOutput
    {
        private readonly StringBuilder sb;

        public StringBuilderOutput(StringBuilder sb)
        {
            this.sb = sb;
        }

        public void Write(string value) => sb.Append(value);

        public void Write(ReadOnlySpan<char> value) => sb.Append(value);
    }

    internal struct TextWriterOutput : ITemplateOutput
    {
        private readonly TextWriter writer;

        public TextWriterOutput(TextWriter writer)
        {
            this.writer = writer;
        }

        public void Write(string value) => writer.Write(value);

        public void Write(ReadOnlySpan<char> value) => writer.Write(value);
    }

    internal class Parser
    {
        // Builder-side AST storage (mutated only under parseLock)
        private readonly object parseLock = new object();
        private List<RootData> allRoots;
        private List<IfData> allIfs;
        private List<AccessPath> allIdents;
        private List<DefineData> allDefines;
        private List<Nodes> allChildren;
        private List<TemplateData> allTemplateCalls;
        private List<RangeData> allRanges;
        private List<WithData> allWiths;
        private List<BlockData> allBlocks;
        private List<string> allHtml;
        private List<FuncCallData> allFuncCalls;
        private Dictionary<string, int> templateLookup;

        // Immutable published snapshot read lock-free by concurrent Execute calls
        private volatile CompiledState compiledState;

        // Shared by concurrent Eval calls; null value caches a known-missing member/path
        internal ConcurrentDictionary<(Type, string, bool), Func<object, object>> accessors;

        private static readonly Func<object, object> IdentityAccessor = x => x;

        private static readonly MethodInfo ResolveDynamicMethod =
            typeof(Parser).GetMethod(nameof(ResolveDynamic), BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo TryGetDictValueMethod =
            typeof(Parser).GetMethod(nameof(TryGetDictValue), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo TryGetReadOnlyDictValueMethod =
            typeof(Parser).GetMethod(nameof(TryGetReadOnlyDictValue), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo TryGetNonGenericDictValueMethod =
            typeof(Parser).GetMethod(nameof(TryGetNonGenericDictValue), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo GetArrayElementMethod =
            typeof(Parser).GetMethod(nameof(GetArrayElement), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo GetReadOnlyListElementMethod =
            typeof(Parser).GetMethod(nameof(GetReadOnlyListElement), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo GetListElementMethod =
            typeof(Parser).GetMethod(nameof(GetListElement), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo GetNonGenericListElementMethod =
            typeof(Parser).GetMethod(nameof(GetNonGenericListElement), BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo ThrowIndexOutOfRangeMethod =
            typeof(Parser).GetMethod(nameof(ThrowIndexOutOfRange), BindingFlags.Static | BindingFlags.NonPublic);

        private readonly bool autoEscapeHtml;
        private readonly int maxParseDepth;
        private readonly int maxExecutionDepth;
        private readonly IFormatProvider formatProvider;
        private readonly Dictionary<string, Func<object[], object>> funcs;

        // Transient per-parse state (used only under parseLock)
        private List<Token> tokens;
        private int pos;
        private Lexer lexer;
        private int parseDepth;
        private string rootName;

        public Parser(
            bool autoEscapeHtml = false,
            int maxParseDepth = TemplateOptions.DefaultMaxParseDepth,
            int maxExecutionDepth = TemplateOptions.DefaultMaxExecutionDepth,
            IFormatProvider formatProvider = null,
            Dictionary<string, Func<object[], object>> funcs = null)
        {
            this.autoEscapeHtml = autoEscapeHtml;
            this.maxParseDepth = maxParseDepth;
            this.maxExecutionDepth = maxExecutionDepth;
            this.formatProvider = formatProvider ?? CultureInfo.InvariantCulture;
            this.funcs = funcs;
            InitializeState();
        }

        private void InitializeState()
        {
            pos = 0;
            parseDepth = 0;
            tokens = null;
            allIfs = new List<IfData>();
            allIdents = new List<AccessPath>();
            allDefines = new List<DefineData>();
            allChildren = new List<Nodes>();
            allTemplateCalls = new List<TemplateData>();
            allRanges = new List<RangeData>();
            allWiths = new List<WithData>();
            allBlocks = new List<BlockData>();
            allHtml = new List<string>();
            allFuncCalls = new List<FuncCallData>();
            allRoots = new List<RootData>();
            templateLookup = new Dictionary<string, int>(StringComparer.Ordinal);

            accessors = new ConcurrentDictionary<(Type, string, bool), Func<object, object>>();

            allIdents.Add(AccessPath.Root);
            PublishCompiledState();
        }

        private ParserSnapshot TakeSnapshot()
        {
            return new ParserSnapshot(
                allRoots.Count,
                allIfs.Count,
                allIdents.Count,
                allDefines.Count,
                allChildren.Count,
                allTemplateCalls.Count,
                allRanges.Count,
                allWiths.Count,
                allBlocks.Count,
                allHtml.Count,
                allFuncCalls.Count,
                new Dictionary<string, int>(templateLookup, StringComparer.Ordinal));
        }

        private void Restore(ParserSnapshot snapshot)
        {
            Truncate(allRoots, snapshot.RootsCount);
            Truncate(allIfs, snapshot.IfsCount);
            Truncate(allIdents, snapshot.IdentsCount);
            Truncate(allDefines, snapshot.DefinesCount);
            Truncate(allChildren, snapshot.ChildrenCount);
            Truncate(allTemplateCalls, snapshot.TemplateCallsCount);
            Truncate(allRanges, snapshot.RangesCount);
            Truncate(allWiths, snapshot.WithsCount);
            Truncate(allBlocks, snapshot.BlocksCount);
            Truncate(allHtml, snapshot.HtmlCount);
            Truncate(allFuncCalls, snapshot.FuncCallsCount);
            templateLookup = snapshot.TemplateLookup;
        }

        private static void Truncate<T>(List<T> list, int count)
        {
            if (list.Count > count)
            {
                list.RemoveRange(count, list.Count - count);
            }
        }

        private void PublishCompiledState()
        {
            var frozenChildren = new Node[allChildren.Count][];
            for (var i = 0; i < allChildren.Count; i++)
            {
                frozenChildren[i] = allChildren[i].ToArray();
            }

            compiledState = new CompiledState(
                allIfs.ToArray(),
                allIdents.ToArray(),
                frozenChildren,
                allTemplateCalls.ToArray(),
                allRanges.ToArray(),
                allWiths.ToArray(),
                allBlocks.ToArray(),
                allHtml.ToArray(),
                allFuncCalls.ToArray(),
                new Dictionary<string, int>(templateLookup, StringComparer.Ordinal));
        }

        internal void Parse(Lexer lex, string rootName)
        {
            lock (parseLock)
            {
                var snapshot = TakeSnapshot();
                try
                {
                    ParseCore(lex, rootName);
                    PublishCompiledState();
                }
                catch
                {
                    Restore(snapshot);
                    throw;
                }
            }
        }

        internal void ParseBatch(string[] fileNames, string[] fileContents)
        {
            lock (parseLock)
            {
                var snapshot = TakeSnapshot();
                try
                {
                    for (var i = 0; i < fileContents.Length; i++)
                    {
                        var lex = new Lexer(ref fileContents[i]);
                        ParseCore(lex, fileNames[i]);
                    }
                    PublishCompiledState();
                }
                catch
                {
                    Restore(snapshot);
                    throw;
                }
            }
        }

        private void ParseCore(Lexer lex, string name)
        {
            rootName = name;
            pos = 0;
            parseDepth = 0;
            lexer = lex;
            tokens = lex.Lex();

            try
            {
                var lexingErrors = tokens.Where(x => x.Kind == TokenKind.Error).ToList();
                if (lexingErrors.Count > 0)
                {
                    var firstError = lexingErrors[0];
                    var line = lexer.GetLine(firstError.Start);
                    var col = lexer.GetColumn(firstError.Start);
                    var errorBuilder = new StringBuilder();
                    errorBuilder.AppendLine($"Syntax errors in {rootName}:");
                    foreach (var errorToken in lexingErrors)
                    {
                        errorBuilder.AppendLine(lexer.GetErrorData(errorToken.DataIdx));
                    }
                    throw new TemplateParseException(errorBuilder.ToString(), rootName, line, col);
                }

                var tree = CreateRootNode(rootName);
                tree.Kind = NodeKind.Root;
                ParseTemplate(tree);
            }
            finally
            {
                tokens = null;
                lexer = null;
                pos = 0;
                parseDepth = 0;
            }
        }

        private TemplateParseException ParseError(string message)
        {
            return ParseErrorAt(pos, message);
        }

        private TemplateParseException ParseErrorAt(int tokenPos, string message)
        {
            var sb = new StringBuilder();
            if (tokens == null || tokens.Count == 0 || lexer == null)
            {
                sb.AppendLine($"Error in '{rootName}': ");
                sb.AppendLine(message);
                return new TemplateParseException(sb.ToString(), rootName);
            }
            var clampedPos = tokenPos < 0 ? 0 : (tokenPos >= tokens.Count ? tokens.Count - 1 : tokenPos);
            var token = tokens[clampedPos];
            var line = lexer.GetLine(token.Start);
            var col = lexer.GetColumn(token.Start);
            var col2 = token.Length > 0 ? col + token.Length - 1 : col;
            sb.AppendLine($"Error in '{rootName}' at {line} {col}-{col2} '{lexer.GetText(token)}': ");
            sb.AppendLine(message);
            return new TemplateParseException(sb.ToString(), rootName, line, col);
        }

        private void ParseTemplate(Node rootNode)
        {
            var isRoot = rootNode.Kind == NodeKind.Root;
            if (!isRoot)
            {
                parseDepth++;
                if (parseDepth > maxParseDepth)
                    throw ParseErrorAt(rootNode.TokenIdx,
                        $"maximum nesting depth ({maxParseDepth}) exceeded");
            }

            try
            {
                var childrenIdx = rootNode.Kind switch
                {
                    NodeKind.Root => allRoots[rootNode.DataIdx].ChildrenIdx,
                    NodeKind.Define => allDefines[rootNode.DataIdx].ChildrenIdx,
                    NodeKind.Block => allBlocks[rootNode.DataIdx].ChildrenIdx,
                    NodeKind.Range => allRanges[rootNode.DataIdx].ChildrenIdx,
                    NodeKind.If => allIfs[rootNode.DataIdx].ChildrenIdxTrue,
                    NodeKind.With => allWiths[rootNode.DataIdx].ChildrenIdxTrue,
                    _ => -1
                };
                Debug.Assert(childrenIdx >= 0, $"{rootNode.Kind} cannot have children");
                var canElse = rootNode.Kind == NodeKind.If || rootNode.Kind == NodeKind.With;

                for (int i = 0; i < tokens.Count; i++)
                {
                    switch (Nth(0))
                    {
                        case TokenKind.Html:
                            allChildren[childrenIdx].Add(CreateHtmlNode());
                            Advance();
                            break;
                        case TokenKind.OpenBraceDouble:
                            var node = ParseExpression();
                            if (node.Kind == NodeKind.End)
                            {
                                if (isRoot)
                                    throw ParseErrorAt(node.TokenIdx, "unexpected {{end}}");
                                return;
                            }
                            if (node.Kind == NodeKind.Else)
                            {
                                // Else switches If/With to its false children, once
                                if (!canElse)
                                    throw ParseErrorAt(node.TokenIdx,
                                        $"unexpected {{{{else}}}} in {rootNode.Kind}");
                                canElse = false;
                                childrenIdx++;
                                break;
                            }
                            allChildren[childrenIdx].Add(node);
                            break;
                        case TokenKind.Eof:
                            if (!isRoot)
                                throw ParseErrorAt(rootNode.TokenIdx,
                                    $"missing {{{{end}}}} for {rootNode.Kind}");
                            return;
                        default:
                            throw ParseError($"Unexpected token {Nth(0)}, expected Html or '{{{{'");
                    }
                }
            }
            finally
            {
                if (!isRoot)
                    parseDepth--;
            }
        }

        private Node ParseExpression()
        {
            Expect(TokenKind.OpenBraceDouble);
            Eat(TokenKind.Dash);
            switch (Nth(0))
            {
                case TokenKind.Comment:
                    return ParseComment();
                case TokenKind.KeywordEnd:
                    return ParseEnd();
                case TokenKind.KeywordElse:
                    return ParseElse();
                case TokenKind.KeywordRange:
                    return ParseRange();
                case TokenKind.KeywordWith:
                    return ParseWith();
                case TokenKind.KeywordIf:
                    return ParseIf();
                case TokenKind.KeywordBlock:
                    return ParseBlock();
                case TokenKind.KeywordDefine:
                    return ParseDefine();
                case TokenKind.KeywordTemplate:
                    return ParseTemplateCall();
                case TokenKind.Dot:
                    var identNode = ParseIdent();
                    identNode.Kind = NodeKind.Expression;
                    Eat(TokenKind.Dash);
                    Expect(TokenKind.ClosingBraceDouble);
                    return identNode;
                case TokenKind.Ident:
                    var funcStart = pos;
                    var funcIdx = ParseFuncCall();
                    Eat(TokenKind.Dash);
                    Expect(TokenKind.ClosingBraceDouble);
                    return new Node(funcStart, funcIdx, NodeKind.FuncExpression);
                default:
                    throw ParseError("not a valid expression");
            }
        }

        private ExprRef ParseValueExpr()
        {
            if (At(TokenKind.Dot))
                return ExprRef.ForPath(ParseIdent().DataIdx);
            if (At(TokenKind.Ident))
                return ExprRef.ForFuncCall(ParseFuncCall());
            throw ParseError("expected '.' or function name");
        }

        private int ParseFuncCall()
        {
            var funcPos = pos;
            var nameToken = ExpectToken(TokenKind.Ident);
            var funcName = lexer.GetText(nameToken);
            if (funcs == null || !funcs.ContainsKey(funcName))
                throw ParseErrorAt(funcPos, $"function '{funcName}' is not defined");

            var args = new List<FuncArg>();
            while (!At(TokenKind.Dash) && !At(TokenKind.ClosingBraceDouble) && !At(TokenKind.Eof))
            {
                switch (Nth(0))
                {
                    case TokenKind.Dot:
                        args.Add(FuncArg.ForPath(ParseIdent().DataIdx));
                        break;
                    case TokenKind.String:
                        var strToken = ExpectToken(TokenKind.String);
                        args.Add(FuncArg.ForLiteral(lexer.GetTextFromStringToken(strToken)));
                        break;
                    case TokenKind.Number:
                        var numPos = pos;
                        var numToken = ExpectToken(TokenKind.Number);
                        var numText = lexer.GetText(numToken);
                        if (int.TryParse(numText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var intVal))
                        {
                            args.Add(FuncArg.ForLiteral(intVal));
                        }
                        else if (long.TryParse(numText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var longVal))
                        {
                            args.Add(FuncArg.ForLiteral(longVal));
                        }
                        else
                        {
                            throw ParseErrorAt(numPos, $"'{numText}' is not a valid integer literal");
                        }
                        break;
                    case TokenKind.Float:
                        var fltPos = pos;
                        var fltToken = ExpectToken(TokenKind.Float);
                        var fltText = lexer.GetText(fltToken);
                        if (!double.TryParse(fltText, NumberStyles.Float, CultureInfo.InvariantCulture, out var dblVal))
                            throw ParseErrorAt(fltPos, $"'{fltText}' is not a valid floating-point literal");
                        args.Add(FuncArg.ForLiteral(dblVal));
                        break;
                    case TokenKind.KeywordTrue:
                        Advance();
                        args.Add(FuncArg.ForLiteral(true));
                        break;
                    case TokenKind.KeywordFalse:
                        Advance();
                        args.Add(FuncArg.ForLiteral(false));
                        break;
                    case TokenKind.KeywordNull:
                        Advance();
                        args.Add(FuncArg.ForLiteral(null));
                        break;
                    default:
                        throw ParseError($"unexpected token '{Nth(0)}' in arguments to function '{funcName}'");
                }
            }

            var dataIdx = allFuncCalls.Count;
            allFuncCalls.Add(new FuncCallData(funcName, args.ToArray()));
            return dataIdx;
        }

        private Node ParseIf()
        {
            var start = pos;
            Expect(TokenKind.KeywordIf);
            var expr = ParseValueExpr();
            var node = CreateIfNode(start, expr);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            ParseTemplate(node);
            return node;
        }

        private Node ParseRange()
        {
            var start = pos;
            Expect(TokenKind.KeywordRange);
            var expr = ParseValueExpr();
            var node = CreateRangeNode(start, expr);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            ParseTemplate(node);
            return node;
        }

        private Node ParseWith()
        {
            var start = pos;
            Expect(TokenKind.KeywordWith);
            var expr = ParseValueExpr();
            var node = CreateWithNode(start, expr);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            ParseTemplate(node);
            return node;
        }

        private Node ParseTemplateCall()
        {
            var start = pos;
            Expect(TokenKind.KeywordTemplate);
            var stringToken = ExpectToken(TokenKind.String);
            // None: no pipeline, the template gets null
            var expr = ExprRef.None;
            if (At(TokenKind.Dot) || At(TokenKind.Ident))
            {
                expr = ParseValueExpr();
            }
            var node = CreateTemplateNode(lexer.GetTextFromStringToken(stringToken), start, expr);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            return node;
        }

        private Node ParseBlock()
        {
            var start = pos;
            Expect(TokenKind.KeywordBlock);
            var stringToken = ExpectToken(TokenKind.String);
            var expr = ExprRef.ForPath(0);
            if (At(TokenKind.Dot) || At(TokenKind.Ident))
            {
                expr = ParseValueExpr();
            }
            var node = CreateBlockNode(lexer.GetTextFromStringToken(stringToken), expr, start);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            ParseTemplate(node);
            return node;
        }

        private Node ParseDefine()
        {
            var start = pos;
            Expect(TokenKind.KeywordDefine);
            var stringToken = ExpectToken(TokenKind.String);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            var node = CreateDefineNode(lexer.GetTextFromStringToken(stringToken), start);
            ParseTemplate(node);
            return node;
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
                case TokenKind.KeywordTrue:
                case TokenKind.KeywordFalse:
                case TokenKind.KeywordNull:
                    return true;
                default:
                    return false;
            }
        }

        private bool IsNextTokenAdjacent(int previousEnd)
        {
            return pos < tokens.Count && tokens[pos].Start == previousEnd;
        }

        private Node ParseIdent()
        {
            var startPos = pos;
            var dotToken = ExpectToken(TokenKind.Dot);
            var prevEnd = dotToken.Start + dotToken.Length;
            var segments = new List<PathSegment>();
            var sb = new StringBuilder();
            sb.Append('.');

            void ParseIndexSuffixes()
            {
                while (At(TokenKind.OpenBracket) && IsNextTokenAdjacent(prevEnd))
                {
                    Advance(); // '['
                    var indexPos = pos;
                    if (!At(TokenKind.Number))
                    {
                        throw ParseErrorAt(indexPos, "expected non-negative integer index inside '[...]'");
                    }
                    var numToken = ExpectToken(TokenKind.Number);
                    var indexText = lexer.GetText(numToken);
                    if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                    {
                        throw ParseErrorAt(indexPos, $"'{indexText}' is not a valid index");
                    }
                    var closeToken = ExpectToken(TokenKind.CloseBracket);
                    prevEnd = closeToken.Start + closeToken.Length;
                    segments.Add(PathSegment.ForIndex(index));
                    sb.Append('[').Append(indexText).Append(']');
                }
            }

            if (At(TokenKind.OpenBracket) && IsNextTokenAdjacent(prevEnd))
            {
                ParseIndexSuffixes();
            }
            else if (IsFieldNameToken(Nth(0)) && IsNextTokenAdjacent(prevEnd))
            {
                var fieldToken = tokens[pos];
                var fieldName = lexer.GetText(fieldToken);
                Advance();
                prevEnd = fieldToken.Start + fieldToken.Length;
                segments.Add(PathSegment.ForMember(fieldName));
                sb.Append(fieldName);
                ParseIndexSuffixes();
            }
            else if (At(TokenKind.Dot) && IsNextTokenAdjacent(prevEnd))
            {
                throw ParseError("unexpected '.' in identifier");
            }

            while (At(TokenKind.Dot) && IsNextTokenAdjacent(prevEnd))
            {
                var sepToken = ExpectToken(TokenKind.Dot);
                prevEnd = sepToken.Start + sepToken.Length;
                if (!IsFieldNameToken(Nth(0)) || !IsNextTokenAdjacent(prevEnd))
                {
                    throw ParseError("expected identifier after '.'");
                }
                var fieldToken = tokens[pos];
                var fieldName = lexer.GetText(fieldToken);
                Advance();
                prevEnd = fieldToken.Start + fieldToken.Length;
                segments.Add(PathSegment.ForMember(fieldName));
                sb.Append('.').Append(fieldName);
                ParseIndexSuffixes();
            }

            var node = CreateIdentNode(startPos, new AccessPath(sb.ToString(), segments.ToArray()));
            return node;
        }

        private Node ParseComment()
        {
            var curPos = pos;
            Expect(TokenKind.Comment);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            return CreateNodeAt(curPos, NodeKind.Comment);
        }

        private Node ParseEnd()
        {
            var curPos = pos;
            Expect(TokenKind.KeywordEnd);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            return CreateNodeAt(curPos, NodeKind.End);
        }

        private Node ParseElse()
        {
            var curPos = pos;
            Expect(TokenKind.KeywordElse);
            Eat(TokenKind.Dash);
            Expect(TokenKind.ClosingBraceDouble);
            return CreateNodeAt(curPos, NodeKind.Else);
        }

        private void Advance()
        {
            Debug.Assert(!Eof());
            pos += 1;
        }

        private bool Eof()
        {
            return pos == tokens.Count;
        }

        private TokenKind Nth(int lookahead)
        {
            if (pos + lookahead >= tokens.Count) return TokenKind.Eof;
            return tokens[pos + lookahead].Kind;
        }

        private bool At(TokenKind kind)
        {
            return Nth(0) == kind;
        }

        private bool Eat(TokenKind kind)
        {
            if (At(kind))
            {
                Advance();
                return true;
            }
            return false;
        }

        private void Expect(TokenKind kind)
        {
            if (Eat(kind))
            {
                return;
            }
            throw ParseError($"expected '{kind}' got '{Nth(0)}'");
        }

        private Token ExpectToken(TokenKind kind)
        {
            if (Eat(kind))
            {
                return tokens[pos - 1];
            }
            throw ParseError($"expected '{kind}' got '{Nth(0)}'");
        }

        private Node CreateHtmlNode()
        {
            var dataIdx = allHtml.Count;
            var html = lexer.GetText(tokens[pos]);
            if (0 <= (pos - 2) && tokens[pos - 2].Kind == TokenKind.Dash)
                html = html.TrimStart();
            if (pos + 2 < tokens.Count && tokens[pos + 2].Kind == TokenKind.Dash)
                html = html.TrimEnd();
            allHtml.Add(html);
            return new Node
            {
                Kind = NodeKind.Html,
                TokenIdx = pos,
                DataIdx = dataIdx,
            };
        }

        private Node CreateRootNode(string name)
        {
            var childrenIdx = allChildren.Count;
            allChildren.Add(new Nodes());
            var rootData = new RootData
            {
                Name = name,
                ChildrenIdx = childrenIdx
            };
            var dataIdx = allRoots.Count;
            allRoots.Add(rootData);
            templateLookup[name] = childrenIdx;
            return new Node
            {
                Kind = NodeKind.Root,
                TokenIdx = -1,
                DataIdx = dataIdx,
            };
        }

        private Node CreateBlockNode(string name, ExprRef dataExpr, int tokenPos)
        {
            var childrenIdx = allChildren.Count;
            allChildren.Add(new Nodes());

            var blockData = new BlockData(name, dataExpr, childrenIdx);
            var dataIdx = allBlocks.Count;
            allBlocks.Add(blockData);
            templateLookup[name] = childrenIdx;
            return new Node
            {
                Kind = NodeKind.Block,
                TokenIdx = tokenPos,
                DataIdx = dataIdx,
            };
        }

        private Node CreateDefineNode(string name, int tokenPos)
        {
            var childrenIdx = allChildren.Count;
            allChildren.Add(new Nodes());

            var defineData = new DefineData(name, childrenIdx);
            var dataIdx = allDefines.Count;
            allDefines.Add(defineData);
            templateLookup[name] = childrenIdx;
            return new Node
            {
                Kind = NodeKind.Define,
                TokenIdx = tokenPos,
                DataIdx = dataIdx,
            };
        }

        private Node CreateNodeAt(int tokenPos, NodeKind kind)
        {
            return new Node
            {
                Kind = kind,
                TokenIdx = tokenPos,
                DataIdx = -1,
            };
        }

        private Node CreateIdentNode(int tokenPos, AccessPath path)
        {
            var dataIdx = allIdents.Count;
            allIdents.Add(path);
            return new Node
            {
                Kind = NodeKind.Ident,
                TokenIdx = tokenPos,
                DataIdx = dataIdx
            };
        }

        private Node CreateTemplateNode(string name, int tokenPos, ExprRef expr)
        {
            var templateData = new TemplateData
            {
                Name = name,
                Expr = expr
            };
            var dataIdx = allTemplateCalls.Count;
            allTemplateCalls.Add(templateData);
            return new Node
            {
                Kind = NodeKind.Template,
                TokenIdx = tokenPos,
                DataIdx = dataIdx
            };
        }

        private Node CreateWithNode(int tokenPos, ExprRef expr)
        {
            var childrenIdx = allChildren.Count;
            allChildren.Add(new Nodes());
            allChildren.Add(new Nodes());
            var dataIdx = allWiths.Count;
            var withData = new WithData
            {
                Expr = expr,
                ChildrenIdxTrue = childrenIdx,
                ChildrenIdxFalse = childrenIdx + 1
            };
            allWiths.Add(withData);
            return new Node
            {
                Kind = NodeKind.With,
                TokenIdx = tokenPos,
                DataIdx = dataIdx
            };
        }

        private Node CreateRangeNode(int tokenPos, ExprRef expr)
        {
            var childrenIdx = allChildren.Count;
            allChildren.Add(new Nodes());

            var dataIdx = allRanges.Count;
            var rangeData = new RangeData
            {
                Expr = expr,
                ChildrenIdx = childrenIdx
            };
            allRanges.Add(rangeData);

            return new Node
            {
                Kind = NodeKind.Range,
                TokenIdx = tokenPos,
                DataIdx = dataIdx
            };
        }

        private Node CreateIfNode(int tokenPos, ExprRef expr)
        {
            var childrenTrue = new Nodes();
            var childrenFalse = new Nodes();
            var childrenIdx = allChildren.Count;
            allChildren.Add(childrenTrue);
            allChildren.Add(childrenFalse);

            var ifData = new IfData
            {
                Expr = expr,
                ChildrenIdxTrue = childrenIdx,
                ChildrenIdxFalse = childrenIdx + 1
            };
            var dataIdx = allIfs.Count;
            allIfs.Add(ifData);

            return new Node
            {
                Kind = NodeKind.If,
                TokenIdx = tokenPos,
                DataIdx = dataIdx
            };
        }

        internal void Execute<TOutput>(string name, object data, ref TOutput output)
            where TOutput : struct, ITemplateOutput
        {
            var state = compiledState;
            var childrenIdx = FindTemplateChildrenIdx(state, name);
            Eval(state, name, state.AllChildren[childrenIdx], data, ref output);
        }

        private void Eval<TOutput>(CompiledState state, string entryTemplateName, Node[] rootNodes, object rootData, ref TOutput output)
            where TOutput : struct, ITemplateOutput
        {
            // Local per call so concurrent executions share no traversal state
            var stack = new Stack<(Node, object)>(64);
            Stack<RangeState> rangeStack = null;
            var callDepth = 0;
            var currentTemplate = entryTemplateName;

            for (var i = rootNodes.Length - 1; i >= 0; i--)
            {
                stack.Push((rootNodes[i], rootData));
            }

            try
            {
                while (stack.Count > 0)
                {
                    var (node, data) = stack.Pop();
                    switch (node.Kind)
                    {
                        case NodeKind.Return:
                            callDepth--;
                            currentTemplate = (string)data;
                            continue;
                        case NodeKind.RangeNext:
                            {
                                var rangeState = rangeStack.Peek();
                                if (rangeState.Enumerator.MoveNext())
                                {
                                    var item = rangeState.Enumerator.Current;
                                    stack.Push((new Node(-1, -1, NodeKind.RangeNext), null));
                                    var children = rangeState.Children;
                                    for (var i = children.Length - 1; i >= 0; i--)
                                    {
                                        stack.Push((children[i], item));
                                    }
                                }
                                else
                                {
                                    rangeStack.Pop();
                                    (rangeState.Enumerator as IDisposable)?.Dispose();
                                }
                            }
                            continue;
                        case NodeKind.Comment:
                            continue;
                        case NodeKind.Expression:
                            {
                                var ident = state.AllIdents[node.DataIdx];
                                var accessor = GetDataAccessorFunction(data, ident, currentTemplate);
                                var value = InvokeAccessor(accessor, data, currentTemplate, ident.RawPath);
                                WriteValue(ref output, value);
                            }
                            break;
                        case NodeKind.FuncExpression:
                            {
                                var value = EvaluateFuncCall(state, node.DataIdx, data, currentTemplate);
                                WriteValue(ref output, value);
                            }
                            break;
                        case NodeKind.Html:
                            {
                                output.Write(state.AllHtml[node.DataIdx]);
                            }
                            break;
                        case NodeKind.If:
                            {
                                var ifData = state.AllIfs[node.DataIdx];
                                var ifVariable = EvaluateExpr(state, ifData.Expr, data, currentTemplate);
                                var children = IsTrue(ifVariable)
                                    ? state.AllChildren[ifData.ChildrenIdxTrue]
                                    : state.AllChildren[ifData.ChildrenIdxFalse];
                                for (var i = children.Length - 1; i >= 0; i--)
                                {
                                    stack.Push((children[i], data));
                                }
                            }
                            break;
                        case NodeKind.With:
                            {
                                var withData = state.AllWiths[node.DataIdx];
                                object withVariable = null;
                                if (withData.Expr.IsFuncCall)
                                {
                                    withVariable = EvaluateFuncCall(state, withData.Expr.Index, data, currentTemplate);
                                }
                                else
                                {
                                    var ident = state.AllIdents[withData.Expr.Index];
                                    if (TryGetDataAccessorFunction(data, ident, out var withAccessor))
                                    {
                                        withVariable = InvokeAccessor(withAccessor, data, currentTemplate, ident.RawPath);
                                    }
                                }
                                var hasData = IsTrue(withVariable);
                                var children = hasData
                                    ? state.AllChildren[withData.ChildrenIdxTrue]
                                    : state.AllChildren[withData.ChildrenIdxFalse];
                                for (var i = children.Length - 1; i >= 0; i--)
                                {
                                    stack.Push((children[i], hasData ? withVariable : data));
                                }
                            }
                            break;
                        case NodeKind.Range:
                            {
                                var rangeData = state.AllRanges[node.DataIdx];
                                var rangeVariable = EvaluateExpr(state, rangeData.Expr, data, currentTemplate);
                                // null ranges over nothing
                                if (rangeVariable == null) break;
                                if (!(rangeVariable is IEnumerable rangeItems))
                                {
                                    var exprName = GetExprDisplayName(state, rangeData.Expr);
                                    throw new TemplateExecutionException(
                                        $"'{exprName}' needs to implement IEnumerable to be used in range expression.",
                                        currentTemplate,
                                        exprName);
                                }

                                var children = state.AllChildren[rangeData.ChildrenIdx];
                                var enumerator = rangeItems.GetEnumerator();
                                var hasFirst = false;
                                try
                                {
                                    hasFirst = enumerator.MoveNext();
                                }
                                catch
                                {
                                    (enumerator as IDisposable)?.Dispose();
                                    throw;
                                }

                                if (hasFirst)
                                {
                                    if (rangeStack == null)
                                        rangeStack = new Stack<RangeState>(4);
                                    rangeStack.Push(new RangeState(enumerator, children));
                                    stack.Push((new Node(-1, -1, NodeKind.RangeNext), null));
                                    var firstItem = enumerator.Current;
                                    for (var i = children.Length - 1; i >= 0; i--)
                                    {
                                        stack.Push((children[i], firstItem));
                                    }
                                }
                                else
                                {
                                    (enumerator as IDisposable)?.Dispose();
                                }
                            }
                            break;
                        case NodeKind.Block:
                            {
                                var blockData = state.AllBlocks[node.DataIdx];
                                var dataVariable = EvaluateExpr(state, blockData.DataExpr, data, currentTemplate);
                                var childrenIdx = FindTemplateChildrenIdx(state, blockData.Name);
                                var children = state.AllChildren[childrenIdx];
                                callDepth++;
                                if (callDepth > maxExecutionDepth)
                                    throw new TemplateExecutionException(
                                        $"Maximum template execution depth ({maxExecutionDepth}) exceeded while executing '{blockData.Name}'.",
                                        blockData.Name);
                                stack.Push((new Node(-1, -1, NodeKind.Return), currentTemplate));
                                currentTemplate = blockData.Name;
                                for (var i = children.Length - 1; i >= 0; i--)
                                {
                                    stack.Push((children[i], dataVariable));
                                }
                            }
                            break;
                        case NodeKind.Template:
                            {
                                var templateData = state.AllTemplateCalls[node.DataIdx];
                                // Like Go, {{template "x"}} without a pipeline passes null
                                object dataVariable = null;
                                if (templateData.Expr.HasValue)
                                {
                                    dataVariable = EvaluateExpr(state, templateData.Expr, data, currentTemplate);
                                }
                                var childrenIdx = FindTemplateChildrenIdx(state, templateData.Name);
                                var children = state.AllChildren[childrenIdx];
                                callDepth++;
                                if (callDepth > maxExecutionDepth)
                                    throw new TemplateExecutionException(
                                        $"Maximum template execution depth ({maxExecutionDepth}) exceeded while executing '{templateData.Name}'.",
                                        templateData.Name);
                                stack.Push((new Node(-1, -1, NodeKind.Return), currentTemplate));
                                currentTemplate = templateData.Name;
                                for (var i = children.Length - 1; i >= 0; i--)
                                {
                                    stack.Push((children[i], dataVariable));
                                }
                            }
                            break;
                        default:
                            break;
                    }
                }
            }
            finally
            {
                if (rangeStack != null)
                {
                    while (rangeStack.Count > 0)
                    {
                        (rangeStack.Pop().Enumerator as IDisposable)?.Dispose();
                    }
                }
            }
        }

        private void WriteValue<TOutput>(ref TOutput output, object value)
            where TOutput : struct, ITemplateOutput
        {
            if (value == null) return;
            if (value is RawHtml raw)
            {
                if (!string.IsNullOrEmpty(raw.Value))
                    output.Write(raw.Value);
            }
            else
            {
                var text = value is IFormattable formattable
                    ? formattable.ToString(null, formatProvider)
                    : value.ToString();
                if (!string.IsNullOrEmpty(text))
                {
                    if (autoEscapeHtml)
                        AppendHtmlEncoded(ref output, text);
                    else
                        output.Write(text);
                }
            }
        }

        private object EvaluateExpr(CompiledState state, ExprRef expr, object data, string currentTemplate)
        {
            if (expr.IsFuncCall)
                return EvaluateFuncCall(state, expr.Index, data, currentTemplate);

            var ident = state.AllIdents[expr.Index];
            var accessor = GetDataAccessorFunction(data, ident, currentTemplate);
            return InvokeAccessor(accessor, data, currentTemplate, ident.RawPath);
        }

        private static string GetExprDisplayName(CompiledState state, ExprRef expr)
        {
            return expr.IsFuncCall
                ? state.AllFuncCalls[expr.Index].FuncName
                : state.AllIdents[expr.Index].RawPath;
        }

        private object EvaluateFuncCall(CompiledState state, int funcCallIdx, object data, string currentTemplate)
        {
            var call = state.AllFuncCalls[funcCallIdx];
            var invoker = funcs[call.FuncName];

            object[] evalArgs;
            if (call.Args.Length == 0)
            {
                evalArgs = Array.Empty<object>();
            }
            else
            {
                evalArgs = new object[call.Args.Length];
                for (var i = 0; i < call.Args.Length; i++)
                {
                    var arg = call.Args[i];
                    if (arg.IsPath)
                    {
                        var ident = state.AllIdents[arg.PathIdx];
                        var accessor = GetDataAccessorFunction(data, ident, currentTemplate);
                        evalArgs[i] = InvokeAccessor(accessor, data, currentTemplate, ident.RawPath);
                    }
                    else
                    {
                        evalArgs[i] = arg.Literal;
                    }
                }
            }

            try
            {
                return invoker(evalArgs);
            }
            catch (TemplateExecutionException ex) when (ex.TemplateName == null)
            {
                throw new TemplateExecutionException(ex.Message, currentTemplate, ex.Expression ?? call.FuncName, ex.InnerException);
            }
            catch (TemplateExecutionException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new TemplateExecutionException(
                    $"Error executing function '{call.FuncName}': {ex.Message}",
                    currentTemplate,
                    call.FuncName,
                    ex);
            }
        }

        private static object InvokeAccessor(Func<object, object> accessor, object data, string templateName, string expression)
        {
            try
            {
                return accessor.Invoke(data);
            }
            catch (TemplateExecutionException ex) when (ex.TemplateName == null)
            {
                throw new TemplateExecutionException(ex.Message, templateName, ex.Expression ?? expression, ex.InnerException);
            }
        }

        private static void AppendHtmlEncoded<TOutput>(ref TOutput output, string text)
            where TOutput : struct, ITemplateOutput
        {
            var lastIndex = 0;
            for (var i = 0; i < text.Length; i++)
            {
                string encoded;
                switch (text[i])
                {
                    case '&': encoded = "&amp;"; break;
                    case '<': encoded = "&lt;"; break;
                    case '>': encoded = "&gt;"; break;
                    case '"': encoded = "&quot;"; break;
                    case '\'': encoded = "&#39;"; break;
                    default: continue;
                }
                if (i > lastIndex)
                    output.Write(text.AsSpan(lastIndex, i - lastIndex));
                output.Write(encoded);
                lastIndex = i + 1;
            }
            if (lastIndex == 0)
                output.Write(text);
            else if (lastIndex < text.Length)
                output.Write(text.AsSpan(lastIndex, text.Length - lastIndex));
        }

        private static int FindTemplateChildrenIdx(CompiledState state, string name)
        {
            if (state.TemplateLookup.TryGetValue(name, out var childrenIdx))
                return childrenIdx;
            throw new TemplateExecutionException($"Template '{name}' was not found.", templateName: name);
        }

        /// <summary>
        /// Go's truth rule for if/with: null, false, numeric zero, ""
        /// and empty collections are false, everything else is true.
        /// </summary>
        internal static bool IsTrue(object value)
        {
            switch (value)
            {
                case bool b: return b;
                case null: return false;
                case string s: return s.Length > 0;
                case RawHtml raw: return !string.IsNullOrEmpty(raw.Value);
                case int i: return i != 0;
                case long l: return l != 0;
                case double d: return d != 0;
                case decimal m: return m != 0;
                case float f: return f != 0;
                case short sh: return sh != 0;
                case byte by: return by != 0;
                case uint ui: return ui != 0;
                case ulong ul: return ul != 0;
                case ushort us: return us != 0;
                case sbyte sb: return sb != 0;
                // Arrays, List<T>, Dictionary: Count without enumerating
                case ICollection c: return c.Count > 0;
                // HashSet<T>, LINQ queries: evaluates up to the first element
                case IEnumerable e:
                    {
                        var it = e.GetEnumerator();
                        try { return it.MoveNext(); }
                        finally { (it as IDisposable)?.Dispose(); }
                    }
                default: return true;
            }
        }

        private object ResolveDynamic(object current, AccessPath remainingPath, bool allowMissing)
        {
            if (current == null)
                return null;
            if (allowMissing)
            {
                return TryGetDataAccessorFunction(current, remainingPath, out var accessor)
                    ? accessor.Invoke(current)
                    : null;
            }
            var strictAccessor = GetDataAccessorFunction(current, remainingPath, null);
            return strictAccessor.Invoke(current);
        }

        private static object TryGetDictValue<TValue>(IDictionary<string, TValue> dict, string key)
        {
            return dict.TryGetValue(key, out var value) ? (object)value : null;
        }

        private static object TryGetReadOnlyDictValue<TValue>(IReadOnlyDictionary<string, TValue> dict, string key)
        {
            return dict.TryGetValue(key, out var value) ? (object)value : null;
        }

        private static object TryGetNonGenericDictValue(IDictionary dict, string key)
        {
            return dict.Contains(key) ? dict[key] : null;
        }

        private static T GetArrayElement<T>(T[] array, int index, string path)
        {
            if ((uint)index >= (uint)array.Length)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (length {array.Length}) while evaluating '{path}'.",
                    expression: path);
            return array[index];
        }

        private static T GetReadOnlyListElement<T>(IReadOnlyList<T> list, int index, string path)
        {
            if ((uint)index >= (uint)list.Count)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (count {list.Count}) while evaluating '{path}'.",
                    expression: path);
            return list[index];
        }

        private static T GetListElement<T>(IList<T> list, int index, string path)
        {
            if ((uint)index >= (uint)list.Count)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (count {list.Count}) while evaluating '{path}'.",
                    expression: path);
            return list[index];
        }

        private static object GetNonGenericListElement(IList list, int index, string path)
        {
            if ((uint)index >= (uint)list.Count)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (count {list.Count}) while evaluating '{path}'.",
                    expression: path);
            return list[index];
        }

        private static T ThrowIndexOutOfRange<T>(int index, string path, Exception inner)
        {
            throw new TemplateExecutionException(
                $"Index {index} is out of range while evaluating '{path}'.",
                expression: path,
                innerException: inner);
        }

        private static bool TryGetGenericInterfaceArgument(Type type, Type genericInterfaceDef, out Type typeArg)
        {
            if (type.IsInterface && type.IsGenericType && type.GetGenericTypeDefinition() == genericInterfaceDef)
            {
                typeArg = type.GetGenericArguments()[0];
                return true;
            }
            foreach (var iface in type.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == genericInterfaceDef)
                {
                    typeArg = iface.GetGenericArguments()[0];
                    return true;
                }
            }
            typeArg = null;
            return false;
        }

        private static bool TryGetStringDictionaryValueType(Type type, Type genericDictDef, out Type valueType)
        {
            if (type.IsInterface && type.IsGenericType && type.GetGenericTypeDefinition() == genericDictDef)
            {
                var args = type.GetGenericArguments();
                if (args[0] == typeof(string))
                {
                    valueType = args[1];
                    return true;
                }
            }
            foreach (var iface in type.GetInterfaces())
            {
                if (iface.IsGenericType && iface.GetGenericTypeDefinition() == genericDictDef)
                {
                    var args = iface.GetGenericArguments();
                    if (args[0] == typeof(string))
                    {
                        valueType = args[1];
                        return true;
                    }
                }
            }
            valueType = null;
            return false;
        }

        private static bool TryBindMember(Expression instance, string memberName, string fullPath, out Expression result, out string error)
        {
            var type = instance.Type;

            if (TryGetStringDictionaryValueType(type, typeof(IDictionary<,>), out var dictValType))
            {
                var method = TryGetDictValueMethod.MakeGenericMethod(dictValType);
                result = Expression.Call(method, instance, Expression.Constant(memberName));
                error = null;
                return true;
            }

            if (TryGetStringDictionaryValueType(type, typeof(IReadOnlyDictionary<,>), out var roDictValType))
            {
                var method = TryGetReadOnlyDictValueMethod.MakeGenericMethod(roDictValType);
                result = Expression.Call(method, instance, Expression.Constant(memberName));
                error = null;
                return true;
            }

            if (typeof(IDictionary).IsAssignableFrom(type))
            {
                result = Expression.Call(TryGetNonGenericDictValueMethod, instance, Expression.Constant(memberName));
                error = null;
                return true;
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (var t = type; t != null; t = t.BaseType)
            {
                var prop = t.GetProperty(memberName, flags);
                if (prop != null && prop.CanRead && prop.GetIndexParameters().Length == 0)
                {
                    result = Expression.Property(instance, prop);
                    error = null;
                    return true;
                }
                var field = t.GetField(memberName, flags);
                if (field != null)
                {
                    result = Expression.Field(instance, field);
                    error = null;
                    return true;
                }
            }

            if (type.IsInterface)
            {
                foreach (var iface in type.GetInterfaces())
                {
                    var prop = iface.GetProperty(memberName, flags);
                    if (prop != null && prop.CanRead && prop.GetIndexParameters().Length == 0)
                    {
                        result = Expression.Property(instance, prop);
                        error = null;
                        return true;
                    }
                }
            }

            result = null;
            error = $"Member '{memberName}' was not found on type '{type.Name}' while evaluating '{fullPath}'.";
            return false;
        }

        private static PropertyInfo FindIntIndexer(Type type)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (var t = type; t != null; t = t.BaseType)
            {
                foreach (var prop in t.GetProperties(flags))
                {
                    if (!prop.CanRead) continue;
                    var indexParams = prop.GetIndexParameters();
                    if (indexParams.Length == 1 && indexParams[0].ParameterType == typeof(int))
                        return prop;
                }
            }
            if (type.IsInterface)
            {
                foreach (var iface in type.GetInterfaces())
                {
                    foreach (var prop in iface.GetProperties(flags))
                    {
                        if (!prop.CanRead) continue;
                        var indexParams = prop.GetIndexParameters();
                        if (indexParams.Length == 1 && indexParams[0].ParameterType == typeof(int))
                            return prop;
                    }
                }
            }
            return null;
        }

        private static bool TryBindIndex(Expression instance, int index, string fullPath, out Expression result, out string error)
        {
            var type = instance.Type;

            if (type.IsArray && type.GetArrayRank() == 1)
            {
                var method = GetArrayElementMethod.MakeGenericMethod(type.GetElementType());
                result = Expression.Call(method, instance, Expression.Constant(index), Expression.Constant(fullPath));
                error = null;
                return true;
            }

            if (TryGetGenericInterfaceArgument(type, typeof(IReadOnlyList<>), out var roElemType))
            {
                var method = GetReadOnlyListElementMethod.MakeGenericMethod(roElemType);
                result = Expression.Call(method, instance, Expression.Constant(index), Expression.Constant(fullPath));
                error = null;
                return true;
            }

            if (TryGetGenericInterfaceArgument(type, typeof(IList<>), out var listElemType))
            {
                var method = GetListElementMethod.MakeGenericMethod(listElemType);
                result = Expression.Call(method, instance, Expression.Constant(index), Expression.Constant(fullPath));
                error = null;
                return true;
            }

            if (typeof(IList).IsAssignableFrom(type))
            {
                result = Expression.Call(GetNonGenericListElementMethod, instance, Expression.Constant(index), Expression.Constant(fullPath));
                error = null;
                return true;
            }

            var indexerProp = FindIntIndexer(type);
            if (indexerProp != null)
            {
                var indexAccess = Expression.Property(instance, indexerProp, Expression.Constant(index));
                var argOutOfRangeEx = Expression.Parameter(typeof(ArgumentOutOfRangeException), "ex");
                var idxOutOfRangeEx = Expression.Parameter(typeof(IndexOutOfRangeException), "ex");
                var throwMethod = ThrowIndexOutOfRangeMethod.MakeGenericMethod(indexerProp.PropertyType);
                result = Expression.TryCatch(
                    indexAccess,
                    Expression.Catch(argOutOfRangeEx, Expression.Call(throwMethod, Expression.Constant(index), Expression.Constant(fullPath), argOutOfRangeEx)),
                    Expression.Catch(idxOutOfRangeEx, Expression.Call(throwMethod, Expression.Constant(index), Expression.Constant(fullPath), idxOutOfRangeEx)));
                error = null;
                return true;
            }

            result = null;
            error = $"Type '{type.Name}' does not support integer indexing while evaluating '{fullPath}'.";
            return false;
        }

        private bool TryCreateAccessorFunc(Type rootType, AccessPath path, bool allowMissing, out Func<object, object> accessor, out string error)
        {
            var objParameterExpr = Expression.Parameter(typeof(object), "instance");
            var returnTarget = Expression.Label(typeof(object));
            var variables = new List<ParameterExpression>();
            var body = new List<Expression>();

            Expression current = Expression.Convert(objParameterExpr, rootType);

            void AddNullGuard()
            {
                var underlying = Nullable.GetUnderlyingType(current.Type);
                if (underlying != null)
                {
                    var temp = Expression.Variable(current.Type);
                    variables.Add(temp);
                    body.Add(Expression.Assign(temp, current));
                    body.Add(Expression.IfThen(
                        Expression.Not(Expression.Property(temp, "HasValue")),
                        Expression.Return(returnTarget, Expression.Constant(null, typeof(object)))));
                    current = Expression.Property(temp, "Value");
                }
                else if (!current.Type.IsValueType)
                {
                    var temp = Expression.Variable(current.Type);
                    variables.Add(temp);
                    body.Add(Expression.Assign(temp, current));
                    body.Add(Expression.IfThen(
                        Expression.ReferenceEqual(temp, Expression.Constant(null, current.Type)),
                        Expression.Return(returnTarget, Expression.Constant(null, typeof(object)))));
                    current = temp;
                }
            }

            var segments = path.Segments;
            for (var i = 0; i < segments.Length; i++)
            {
                if (i > 0)
                {
                    AddNullGuard();
                }

                if (current.Type == typeof(object))
                {
                    var remaining = path.Slice(i);
                    current = Expression.Call(
                        Expression.Constant(this),
                        ResolveDynamicMethod,
                        current,
                        Expression.Constant(remaining),
                        Expression.Constant(allowMissing));
                    break;
                }

                var seg = segments[i];
                if (seg.IsIndex)
                {
                    if (!TryBindIndex(current, seg.Index, path.RawPath, out current, out error))
                    {
                        accessor = null;
                        return false;
                    }
                }
                else
                {
                    if (!TryBindMember(current, seg.MemberName, path.RawPath, out current, out error))
                    {
                        accessor = null;
                        return false;
                    }
                }
            }

            body.Add(Expression.Label(returnTarget, Expression.Convert(current, typeof(object))));
            var block = Expression.Block(variables, body);
            accessor = Expression.Lambda<Func<object, object>>(block, objParameterExpr).Compile();
            error = null;
            return true;
        }

        internal bool TryGetDataAccessorFunction(object data, AccessPath path, out Func<object, object> accessor)
        {
            if (path.IsRoot)
            {
                accessor = IdentityAccessor;
                return true;
            }
            if (data is null)
            {
                accessor = null;
                return false;
            }

            var key = (data.GetType(), path.RawPath, true);
            if (accessors.TryGetValue(key, out var cached))
            {
                accessor = cached;
                return cached != null;
            }

            TryCreateAccessorFunc(key.Item1, path, allowMissing: true, out var created, out _);
            // Cache null as well so missing properties in {{with}} never throw or re-reflect
            var stored = accessors.GetOrAdd(key, created);
            accessor = stored;
            return stored != null;
        }

        internal Func<object, object> GetDataAccessorFunction(object data, AccessPath path, string templateName)
        {
            if (path.IsRoot)
            {
                return IdentityAccessor;
            }
            if (data is null)
            {
                throw new TemplateExecutionException(
                    $"Cannot evaluate '{path.RawPath}': data is null.",
                    templateName,
                    path.RawPath);
            }

            var key = (data.GetType(), path.RawPath, false);
            if (accessors.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            if (!TryCreateAccessorFunc(key.Item1, path, allowMissing: false, out var accessor, out var error))
            {
                throw new TemplateExecutionException(error, templateName, path.RawPath);
            }

            return accessors.GetOrAdd(key, accessor);
        }
    }

    internal sealed class CompiledState
    {
        internal readonly IfData[] AllIfs;
        internal readonly AccessPath[] AllIdents;
        internal readonly Node[][] AllChildren;
        internal readonly TemplateData[] AllTemplateCalls;
        internal readonly RangeData[] AllRanges;
        internal readonly WithData[] AllWiths;
        internal readonly BlockData[] AllBlocks;
        internal readonly string[] AllHtml;
        internal readonly FuncCallData[] AllFuncCalls;
        internal readonly Dictionary<string, int> TemplateLookup;

        internal CompiledState(
            IfData[] allIfs,
            AccessPath[] allIdents,
            Node[][] allChildren,
            TemplateData[] allTemplateCalls,
            RangeData[] allRanges,
            WithData[] allWiths,
            BlockData[] allBlocks,
            string[] allHtml,
            FuncCallData[] allFuncCalls,
            Dictionary<string, int> templateLookup)
        {
            AllIfs = allIfs;
            AllIdents = allIdents;
            AllChildren = allChildren;
            AllTemplateCalls = allTemplateCalls;
            AllRanges = allRanges;
            AllWiths = allWiths;
            AllBlocks = allBlocks;
            AllHtml = allHtml;
            AllFuncCalls = allFuncCalls;
            TemplateLookup = templateLookup;
        }
    }

    internal readonly struct RangeState
    {
        internal readonly IEnumerator Enumerator;
        internal readonly Node[] Children;

        internal RangeState(IEnumerator enumerator, Node[] children)
        {
            Enumerator = enumerator;
            Children = children;
        }
    }

    internal readonly struct PathSegment
    {
        internal readonly string MemberName;
        internal readonly int Index;

        internal bool IsIndex => MemberName == null;

        private PathSegment(string memberName, int index)
        {
            MemberName = memberName;
            Index = index;
        }

        internal static PathSegment ForMember(string memberName) => new PathSegment(memberName, -1);

        internal static PathSegment ForIndex(int index) => new PathSegment(null, index);
    }

    internal readonly struct AccessPath
    {
        internal static readonly AccessPath Root = new AccessPath(".", Array.Empty<PathSegment>());

        internal readonly string RawPath;
        internal readonly PathSegment[] Segments;

        internal bool IsRoot => Segments.Length == 0;

        internal AccessPath(string rawPath, PathSegment[] segments)
        {
            RawPath = rawPath;
            Segments = segments;
        }

        internal AccessPath Slice(int startIndex)
        {
            if (startIndex >= Segments.Length)
                return Root;
            var remaining = new PathSegment[Segments.Length - startIndex];
            Array.Copy(Segments, startIndex, remaining, 0, remaining.Length);
            var sb = new StringBuilder();
            for (var i = 0; i < remaining.Length; i++)
            {
                if (remaining[i].IsIndex)
                {
                    if (i == 0) sb.Append('.');
                    sb.Append('[').Append(remaining[i].Index).Append(']');
                }
                else
                {
                    sb.Append('.').Append(remaining[i].MemberName);
                }
            }
            return new AccessPath(sb.ToString(), remaining);
        }
    }

    internal enum NodeKind
    {
        Root,
        End,
        Else,
        Html,
        Ident,
        Define,
        Block,
        With,
        Template,
        Range,
        RangeNext,
        If,
        Expression,
        FuncExpression,
        Comment,
        Return,
        Error
    }

    internal readonly struct ExprRef
    {
        internal readonly int Index;
        internal readonly bool IsFuncCall;

        internal bool HasValue => Index >= 0;

        internal static ExprRef None => new ExprRef(-1, false);

        private ExprRef(int index, bool isFuncCall)
        {
            Index = index;
            IsFuncCall = isFuncCall;
        }

        internal static ExprRef ForPath(int identIdx) => new ExprRef(identIdx, false);

        internal static ExprRef ForFuncCall(int funcCallIdx) => new ExprRef(funcCallIdx, true);
    }

    internal readonly struct FuncArg
    {
        internal readonly int PathIdx;
        internal readonly object Literal;

        internal bool IsPath => PathIdx >= 0;

        private FuncArg(int pathIdx, object literal)
        {
            PathIdx = pathIdx;
            Literal = literal;
        }

        internal static FuncArg ForPath(int pathIdx) => new FuncArg(pathIdx, null);

        internal static FuncArg ForLiteral(object value) => new FuncArg(-1, value);
    }

    internal readonly struct FuncCallData
    {
        internal readonly string FuncName;
        internal readonly FuncArg[] Args;

        internal FuncCallData(string funcName, FuncArg[] args)
        {
            FuncName = funcName;
            Args = args;
        }
    }

    internal readonly struct ParserSnapshot
    {
        internal readonly int RootsCount;
        internal readonly int IfsCount;
        internal readonly int IdentsCount;
        internal readonly int DefinesCount;
        internal readonly int ChildrenCount;
        internal readonly int TemplateCallsCount;
        internal readonly int RangesCount;
        internal readonly int WithsCount;
        internal readonly int BlocksCount;
        internal readonly int HtmlCount;
        internal readonly int FuncCallsCount;
        internal readonly Dictionary<string, int> TemplateLookup;

        internal ParserSnapshot(
            int rootsCount,
            int ifsCount,
            int identsCount,
            int definesCount,
            int childrenCount,
            int templateCallsCount,
            int rangesCount,
            int withsCount,
            int blocksCount,
            int htmlCount,
            int funcCallsCount,
            Dictionary<string, int> templateLookup)
        {
            RootsCount = rootsCount;
            IfsCount = ifsCount;
            IdentsCount = identsCount;
            DefinesCount = definesCount;
            ChildrenCount = childrenCount;
            TemplateCallsCount = templateCallsCount;
            RangesCount = rangesCount;
            WithsCount = withsCount;
            BlocksCount = blocksCount;
            HtmlCount = htmlCount;
            FuncCallsCount = funcCallsCount;
            TemplateLookup = templateLookup;
        }
    }

    internal struct Node
    {
        internal int TokenIdx;
        internal int DataIdx;
        internal NodeKind Kind;

        public Node(int tokenIndex, int dataIndex, NodeKind kind)
        {
            TokenIdx = tokenIndex;
            DataIdx = dataIndex;
            Kind = kind;
        }
    }

    internal struct RootData
    {
        internal string Name;
        internal int ChildrenIdx;

        public RootData(string name, int childrenIdx)
        {
            Name = name;
            ChildrenIdx = childrenIdx;
        }
    }

    internal struct DefineData
    {
        internal string Name;
        internal int ChildrenIdx;

        public DefineData(string name, int childrenIdx)
        {
            Name = name;
            ChildrenIdx = childrenIdx;
        }
    }

    internal struct BlockData
    {
        internal string Name;
        internal ExprRef DataExpr;
        internal int ChildrenIdx;

        public BlockData(string name, ExprRef dataExpr, int childrenIdx)
        {
            Name = name;
            DataExpr = dataExpr;
            ChildrenIdx = childrenIdx;
        }
    }

    internal struct TemplateData
    {
        internal string Name;
        internal ExprRef Expr;
    }

    internal struct WithData
    {
        internal ExprRef Expr;
        internal int ChildrenIdxTrue;
        internal int ChildrenIdxFalse;
    }

    internal struct RangeData
    {
        internal ExprRef Expr;
        internal int ChildrenIdx;
    }

    internal struct IfData
    {
        internal ExprRef Expr;
        internal int ChildrenIdxTrue;
        internal int ChildrenIdxFalse;

        public IfData(ExprRef expr, int childrenIdxTrue, int childrenIdxFalse)
        {
            Expr = expr;
            ChildrenIdxTrue = childrenIdxTrue;
            ChildrenIdxFalse = childrenIdxFalse;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SyncSentry.Editor.Analysis
{
    public sealed class ClassInfo
    {
        public string Name { get; set; }
        public string BaseTypeName { get; set; }
        public string FilePath { get; set; }
        public ClassDeclarationSyntax Declaration { get; set; }
        public SyncModeKind? ExplicitSyncMode { get; set; }
        public HashSet<string> SyncedFields { get; } = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, string> SyncedFieldTypes { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, int> SyncedFieldLines { get; } = new Dictionary<string, int>(StringComparer.Ordinal);
        public Dictionary<string, string> FieldChangeCallbacks { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<MethodDeclarationSyntax> Methods { get; } = new List<MethodDeclarationSyntax>();
    }

    public sealed class ProjectTypeIndex
    {
        private readonly List<ClassInfo> _classes = new List<ClassInfo>();
        private readonly Dictionary<string, List<ClassInfo>> _byName = new Dictionary<string, List<ClassInfo>>(StringComparer.Ordinal);

        public IReadOnlyList<ClassInfo> Classes => _classes;

        public ProjectTypeIndex(IEnumerable<SourceDocument> documents)
        {
            if (documents == null) return;

            foreach (SourceDocument doc in documents)
            {
                if (doc == null) continue;
                SyntaxNode root = doc.Tree.GetRoot();
                foreach (ClassDeclarationSyntax classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    ClassInfo info = BuildClassInfo(doc.FilePath, classDecl);
                    _classes.Add(info);
                    if (!_byName.TryGetValue(info.Name, out List<ClassInfo> bucket))
                    {
                        bucket = new List<ClassInfo>();
                        _byName[info.Name] = bucket;
                    }
                    bucket.Add(info);
                }
            }
        }

        public IEnumerable<ClassInfo> GetClassesInDocument(SourceDocument doc)
        {
            if (doc == null) return Enumerable.Empty<ClassInfo>();
            return _classes.Where(c => string.Equals(c.FilePath, doc.FilePath, StringComparison.OrdinalIgnoreCase));
        }

        public ClassInfo FindClass(string typeName)
        {
            string simple = SimplifyTypeName(typeName);
            if (string.IsNullOrEmpty(simple)) return null;
            return _byName.TryGetValue(simple, out List<ClassInfo> list) && list.Count > 0 ? list[0] : null;
        }

        public bool InheritsFromUdonSharpBehaviour(ClassInfo cls)
        {
            if (cls == null) return false;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ClassInfo current = cls;

            while (current != null && visited.Add(current.Name))
            {
                string baseSimple = SimplifyTypeName(current.BaseTypeName);
                if (string.IsNullOrEmpty(baseSimple)) return false;
                if (string.Equals(baseSimple, "UdonSharpBehaviour", StringComparison.Ordinal)) return true;
                current = FindClass(baseSimple);
            }

            return false;
        }

        public SyncModeKind ResolveSyncMode(ClassInfo cls)
        {
            if (cls == null) return SyncModeKind.Unknown;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ClassInfo current = cls;

            while (current != null && visited.Add(current.Name))
            {
                if (current.ExplicitSyncMode.HasValue)
                {
                    return current.ExplicitSyncMode.Value;
                }
                current = FindClass(current.BaseTypeName);
            }

            return SyncModeKind.Any;
        }

        public HashSet<string> GetAllSyncedFields(ClassInfo cls)
        {
            var fields = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ClassInfo current = cls;

            while (current != null && visited.Add(current.Name))
            {
                foreach (string field in current.SyncedFields)
                {
                    fields.Add(field);
                }
                current = FindClass(current.BaseTypeName);
            }

            return fields;
        }

        public Dictionary<string, string> GetAllSyncedFieldTypes(ClassInfo cls)
        {
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ClassInfo current = cls;

            while (current != null && visited.Add(current.Name))
            {
                foreach (KeyValuePair<string, string> kvp in current.SyncedFieldTypes)
                {
                    if (!types.ContainsKey(kvp.Key))
                    {
                        types[kvp.Key] = kvp.Value;
                    }
                }
                current = FindClass(current.BaseTypeName);
            }

            return types;
        }

        public IReadOnlyList<MethodDeclarationSyntax> GetAllMethods(ClassInfo cls)
        {
            var result = new List<MethodDeclarationSyntax>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            ClassInfo current = cls;

            while (current != null && visited.Add(current.Name))
            {
                result.AddRange(current.Methods);
                current = FindClass(current.BaseTypeName);
            }

            return result;
        }

        private static ClassInfo BuildClassInfo(string filePath, ClassDeclarationSyntax classDecl)
        {
            var info = new ClassInfo
            {
                Name = classDecl.Identifier.ValueText,
                FilePath = filePath,
                Declaration = classDecl,
                ExplicitSyncMode = ExtractSyncMode(classDecl)
            };

            if (classDecl.BaseList != null && classDecl.BaseList.Types.Count > 0)
            {
                info.BaseTypeName = classDecl.BaseList.Types[0].Type.ToString();
            }

            foreach (MemberDeclarationSyntax member in classDecl.Members)
            {
                if (member is FieldDeclarationSyntax field)
                {
                    InspectField(field, info);
                }
                else if (member is MethodDeclarationSyntax method)
                {
                    info.Methods.Add(method);
                }
            }

            return info;
        }

        private static void InspectField(FieldDeclarationSyntax field, ClassInfo info)
        {
            bool hasUdonSynced = false;
            bool notSynced = false;
            string callbackProp = null;

            foreach (AttributeSyntax attr in field.AttributeLists.SelectMany(l => l.Attributes))
            {
                string attrName = SimplifyAttributeName(attr.Name);
                if (string.Equals(attrName, "UdonSynced", StringComparison.Ordinal))
                {
                    hasUdonSynced = true;
                    if (attr.ArgumentList != null && attr.ArgumentList.Arguments.Count > 0)
                    {
                        string argText = attr.ArgumentList.Arguments[0].Expression.ToString();
                        if (argText.EndsWith("NotSynced", StringComparison.Ordinal))
                        {
                            notSynced = true;
                        }
                    }
                }
                else if (string.Equals(attrName, "FieldChangeCallback", StringComparison.Ordinal))
                {
                    if (attr.ArgumentList != null && attr.ArgumentList.Arguments.Count > 0)
                    {
                        ExpressionSyntax expr = attr.ArgumentList.Arguments[0].Expression;
                        if (expr is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression))
                        {
                            callbackProp = literal.Token.ValueText;
                        }
                        else if (expr is InvocationExpressionSyntax inv &&
                                 inv.Expression is IdentifierNameSyntax id &&
                                 id.Identifier.ValueText == "nameof" &&
                                 inv.ArgumentList != null &&
                                 inv.ArgumentList.Arguments.Count == 1)
                        {
                            callbackProp = SimplifyTypeName(inv.ArgumentList.Arguments[0].Expression.ToString());
                        }
                    }
                }
            }

            if (!hasUdonSynced || notSynced) return;

            string typeName = field.Declaration.Type.ToString().Trim();
            foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
            {
                string fieldName = variable.Identifier.ValueText;
                info.SyncedFields.Add(fieldName);
                info.SyncedFieldTypes[fieldName] = typeName;
                info.SyncedFieldLines[fieldName] = variable.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                if (!string.IsNullOrEmpty(callbackProp))
                {
                    info.FieldChangeCallbacks[fieldName] = callbackProp;
                }
            }
        }

        private static SyncModeKind? ExtractSyncMode(ClassDeclarationSyntax classDecl)
        {
            foreach (AttributeSyntax attr in classDecl.AttributeLists.SelectMany(l => l.Attributes))
            {
                if (!string.Equals(SimplifyAttributeName(attr.Name), "UdonBehaviourSyncMode", StringComparison.Ordinal))
                {
                    continue;
                }

                if (attr.ArgumentList == null || attr.ArgumentList.Arguments.Count == 0)
                {
                    return SyncModeKind.Any;
                }

                string raw = attr.ArgumentList.Arguments[0].Expression.ToString();
                string mode = SimplifyTypeName(raw);
                switch (mode)
                {
                    case "Manual":
                        return SyncModeKind.Manual;
                    case "Continuous":
                        return SyncModeKind.Continuous;
                    case "None":
                        return SyncModeKind.None;
                    case "NoVariableSync":
                        return SyncModeKind.NoVariableSync;
                    case "Any":
                        return SyncModeKind.Any;
                    default:
                        return SyncModeKind.Unknown;
                }
            }

            return null;
        }

        public static string SimplifyTypeName(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName)) return string.Empty;
            string clean = typeName.Trim();
            int genericIdx = clean.IndexOf('<');
            if (genericIdx >= 0) clean = clean.Substring(0, genericIdx);
            int dotIdx = clean.LastIndexOf('.');
            if (dotIdx >= 0 && dotIdx + 1 < clean.Length) clean = clean.Substring(dotIdx + 1);
            return clean.Trim();
        }

        public static string SimplifyAttributeName(NameSyntax name)
        {
            string simple = SimplifyTypeName(name != null ? name.ToString() : string.Empty);
            if (simple.EndsWith("Attribute", StringComparison.Ordinal) && simple.Length > "Attribute".Length)
            {
                simple = simple.Substring(0, simple.Length - "Attribute".Length);
            }
            return simple;
        }
    }
}

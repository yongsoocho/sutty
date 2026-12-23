using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Sessions;
using sutty.UI.Helpers;
using sutty.UI.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class FileTreePanel
{
    private sealed class BrowserLocation
    {
        public string LocalPath = "";
        public string RemotePath = "/";
        public readonly HashSet<string> LocalExpanded = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> RemoteExpanded = new(StringComparer.Ordinal);
    }

    private const int DirectoryPageSize = 256;
    private sealed record DirectoryPage((string Name, string Path)[] Entries, int Offset);

    /// <summary>
    /// The folder behind each node of one tree. The managed TreeViewNode is only a wrapper: XAML keeps
    /// the native node, so an unreferenced wrapper can be collected while its row is still on screen,
    /// and anything attached to it weakly is lost. Hold the wrappers until the tree is cleared.
    /// </summary>
    private sealed class DirectoryNodes
    {
        public readonly Dictionary<TreeViewNode, string> Paths = [];
        public readonly Dictionary<TreeViewNode, DirectoryPage> Pages = [];
    }

    private readonly DirectoryNodes _localNodes = new();
    private readonly DirectoryNodes _remoteNodes = new();
    private readonly ConditionalWeakTable<ISshSession, BrowserLocation> _locations = new();
    private readonly HashSet<TreeViewNode> _loadingDirectories = [];
    private readonly LocalFileBrowserService _localDirectories = new();
    private BrowserLocation _location = new();
    private bool _clearingDirectoryRoot;

    private DirectoryNodes NodesOf(TreeView tree) => tree == LocalDirectoryTree ? _localNodes : _remoteNodes;

    private static TreeViewNode DirectoryNode(DirectoryNodes nodes, string name, string path)
    {
        var node = new TreeViewNode { Content = name, HasUnrealizedChildren = true };
        nodes.Paths.Add(node, path);
        return node;
    }

    private void ClearDirectoryRoot(TreeView tree)
    {
        _clearingDirectoryRoot = true;
        try { tree.RootNodes.Clear(); }
        finally { _clearingDirectoryRoot = false; }
        var nodes = NodesOf(tree);
        nodes.Paths.Clear();
        nodes.Pages.Clear();
    }

    private void RefreshDirectoryRoot(TreeView tree)
    {
        if (tree.RootNodes.Count == 0 || !NodesOf(tree).Paths.TryGetValue(tree.RootNodes[0], out var path)) return;
        ClearDirectoryRoot(tree);
        SetDirectoryRoot(tree, path);
    }

    private void SetDirectoryRoot(TreeView tree, string? path)
    {
        if (string.IsNullOrEmpty(path)) { ClearDirectoryRoot(tree); return; }
        var local = tree == LocalDirectoryTree;
        var expanded = local ? _location.LocalExpanded : _location.RemoteExpanded;
        if (tree.RootNodes.Count == 1 && NodesOf(tree).Paths.TryGetValue(tree.RootNodes[0], out var current) &&
            string.Equals(path, current, local ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return;
        ClearDirectoryRoot(tree);
        var root = DirectoryNode(NodesOf(tree), path, path);
        tree.RootNodes.Add(root);
        if (expanded.Contains(path)) root.IsExpanded = true;
    }

    /// <summary>
    /// Empties a folder and reports whether it was open. WinUI collapses a node when its children are
    /// cleared, even if there were none, so the caller opens it again once the new rows are in place.
    /// </summary>
    private static bool ClearChildren(TreeViewNode node)
    {
        var open = node.IsExpanded;
        if (node.Children.Count > 0) node.Children.Clear();
        return open;
    }

    private async void DirectoryTree_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        var node = args.Node;
        var nodes = NodesOf(sender);
        if (node is null || !nodes.Paths.TryGetValue(node, out var path)) return;
        var local = sender == LocalDirectoryTree;
        var expanded = local ? _location.LocalExpanded : _location.RemoteExpanded;
        expanded.Add(path);
        if (!node.HasUnrealizedChildren || !_loadingDirectories.Add(node)) return;
        var version = _sessionVersion;
        var token = _sessionCts.Token;
        var root = sender.RootNodes.FirstOrDefault();
        bool Current() => version == _sessionVersion && !token.IsCancellationRequested &&
            root is not null && sender.RootNodes.Contains(root);
        try
        {
            IEnumerable<(string Name, string Path)> children;
            if (local)
            {
                var entries = await _localDirectories.ListDirectoryAsync(path, token);
                children = entries.Where(entry => entry.IsDirectory && !entry.IsReparsePoint).Select(entry => (entry.Name, entry.FullPath));
            }
            else
            {
                if (_sftp is not { } sftp) return;
                var entries = await sftp.ListDirectoryAsync(path, token);
                children = entries.Where(entry => entry.IsDirectory && !entry.IsSymbolicLink).Select(entry => (entry.Name, entry.FullPath));
            }
            if (!Current()) return;
            var open = ClearChildren(node);
            node.HasUnrealizedChildren = false;
            var ordered = children.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
            AppendDirectoryPage(nodes, node, new DirectoryPage(ordered, 0), expanded);
            if (open) node.IsExpanded = true;
            SelectLoadedDirectory(sender, local ? _location.LocalPath : _location.RemotePath);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!Current()) return;
            var open = ClearChildren(node);
            node.Children.Add(new TreeViewNode { Content = Loc.T("폴더를 읽을 수 없음", "Cannot read folder") + " · " + error.Message });
            node.HasUnrealizedChildren = true;
            if (open) node.IsExpanded = true;
        }
        finally
        {
            _loadingDirectories.Remove(node);
            // A load that ended without a result must not leave an open, empty folder behind.
            if (root is not null && sender.RootNodes.Contains(root) &&
                node.IsExpanded && node.HasUnrealizedChildren && node.Children.Count == 0)
                node.IsExpanded = false;
        }
    }

    private static void AppendDirectoryPage(DirectoryNodes nodes, TreeViewNode parent, DirectoryPage page, HashSet<string> expanded)
    {
        var end = Math.Min(page.Offset + DirectoryPageSize, page.Entries.Length);
        for (var index = page.Offset; index < end; index++)
        {
            var (name, path) = page.Entries[index];
            var child = DirectoryNode(nodes, name, path);
            parent.Children.Add(child);
            if (expanded.Contains(path)) child.IsExpanded = true;
        }
        if (end >= page.Entries.Length) return;
        var count = Math.Min(DirectoryPageSize, page.Entries.Length - end);
        var more = new TreeViewNode { Content = Loc.T($"다음 폴더 {count}개 표시", $"Show next {count} folders") };
        nodes.Pages.Add(more, page with { Offset = end });
        parent.Children.Add(more);
    }

    private void DirectoryTree_Collapsed(TreeView sender, TreeViewCollapsedEventArgs args)
    {
        if (!_clearingDirectoryRoot && args.Node is { } node && NodesOf(sender).Paths.TryGetValue(node, out var path))
            (sender == LocalDirectoryTree ? _location.LocalExpanded : _location.RemoteExpanded).Remove(path);
    }

    private async void DirectoryTree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is not TreeViewNode node) return;
        var nodes = NodesOf(sender);
        if (nodes.Pages.TryGetValue(node, out var page) && node.Parent is { } parent)
        {
            nodes.Pages.Remove(node);
            parent.Children.Remove(node);
            var local = sender == LocalDirectoryTree;
            AppendDirectoryPage(nodes, parent, page, local ? _location.LocalExpanded : _location.RemoteExpanded);
            SelectLoadedDirectory(sender, local ? _location.LocalPath : _location.RemotePath);
            return;
        }
        if (!nodes.Paths.TryGetValue(node, out var path)) return;
        if (sender == LocalDirectoryTree) await NavigateLocalAsync(path);
        else await NavigateToPathAsync(path);
    }

    private void SelectLoadedDirectory(TreeView tree, string path)
    {
        var comparison = tree == LocalDirectoryTree ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var nodes = NodesOf(tree);
        var pending = new Stack<TreeViewNode>(tree.RootNodes);
        while (pending.TryPop(out var node))
        {
            if (nodes.Paths.TryGetValue(node, out var nodePath) && string.Equals(path, nodePath, comparison))
            {
                tree.SelectedNode = node;
                return;
            }
            if (node.IsExpanded)
                foreach (var child in node.Children) pending.Push(child);
        }
        tree.SelectedNode = null;
    }
}

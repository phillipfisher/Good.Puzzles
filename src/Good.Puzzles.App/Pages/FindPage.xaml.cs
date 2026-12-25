using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Pages;

public sealed record PieceItem(int Piece, string Name, string Id);

/// <summary>All pieces that can be moved, as a list for everyone who does not drag them.</summary>
public partial class FindPage : AppPage
{
    private readonly Action<int> _chosen;

    public FindPage(JigsawState state, int? selected, Action<int> chosen)
    {
        InitializeComponent();
        _chosen = chosen;
        Pieces.ItemsSource = state.Groups.Where(g => !g.Placed && !state.IsHidden(g)).SelectMany(g => g.Members).Order()
            .Select(p => new PieceItem(p, Text.DescribePiece(state, p, p == selected), $"piece-{p + 1}")).ToList();
        Prepare();
    }

    private async void OnPiece(object? sender, EventArgs e)
    {
        if (sender is Button { BindingContext: PieceItem item })
        {
            await GoBackAsync();
            _chosen(item.Piece);
        }
    }
}

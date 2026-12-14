using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RohreZuschnittOptimierung.Models;
using RohreZuschnittOptimierung.Services;

namespace RohreZuschnittOptimierung;

public partial class PipeOrdersWindow : Window
{
  private readonly ObservableCollection<PipeOrderListItem> _orders = new();

  public PipeOrdersWindow()
  {
    InitializeComponent();
    OrdersGrid.ItemsSource = _orders;
    Loaded += (_, _) => WindowChromeService.ApplyTheme(this, ThemeService.IsDarkMode);
    ReloadOrders();
  }

  private void Reload_Click(object sender, RoutedEventArgs e) => ReloadOrders();

  private void OrdersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();

  private void ReceiveMaterial_Click(object sender, RoutedEventArgs e)
  {
    var order = GetSelectedOrder();
    if (order is null)
      return;

    if (!TryPromptDeliveredQuantity(order, out var deliveredQuantity))
      return;

    var answer = MessageBox.Show(
      this,
      PipeOrderService.FormatReceiveSummary(order, deliveredQuantity) + Environment.NewLine + Environment.NewLine
      + "Material jetzt ins Lager buchen?",
      $"Wareneingang — {order.OrderReference}",
      MessageBoxButton.YesNo,
      MessageBoxImage.Question);

    if (answer != MessageBoxResult.Yes)
      return;

    try
    {
      PipeOrderService.ReceiveMaterial(order.OrderReference, deliveredQuantity);
      ReloadOrders();
      MessageBox.Show(
        this,
        $"{deliveredQuantity} Stange(n) wurden ins Lager gebucht." + Environment.NewLine
        + "Nach dem Schneiden: „Schnitt verbuchen“.",
        "Wareneingang",
        MessageBoxButton.OK,
        MessageBoxImage.Information);
    }
    catch (Exception ex)
    {
      MessageBox.Show(this, ex.Message, "Wareneingang", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
  }

  private bool TryPromptDeliveredQuantity(PipeOrderRecord order, out int deliveredQuantity)
  {
    var planned = Math.Max(1, order.OrderedNewBarsCount);
    deliveredQuantity = planned;

    var input = new TextBox
    {
      Text = planned.ToString(CultureInfo.CurrentCulture),
      Margin = new Thickness(16, 12, 16, 8),
      Padding = new Thickness(8, 6, 8, 6),
      MinWidth = 240
    };

    var ok = new Button
    {
      Content = "Weiter",
      IsDefault = true,
      MinWidth = 88,
      Margin = new Thickness(0, 0, 8, 0),
      Padding = new Thickness(12, 6, 12, 6)
    };
    var cancel = new Button
    {
      Content = "Abbrechen",
      IsCancel = true,
      MinWidth = 88,
      Padding = new Thickness(12, 6, 12, 6)
    };

    var buttons = new StackPanel
    {
      Orientation = Orientation.Horizontal,
      HorizontalAlignment = HorizontalAlignment.Right,
      Margin = new Thickness(16, 8, 16, 16)
    };
    buttons.Children.Add(ok);
    buttons.Children.Add(cancel);

    var root = new StackPanel();
    root.Children.Add(new TextBlock
    {
      Text = $"Wie viele Stangen wurden geliefert?\nGeplant laut Bestellliste: {planned}",
      Margin = new Thickness(16, 16, 16, 0),
      TextWrapping = TextWrapping.Wrap,
      FontWeight = FontWeights.SemiBold
    });
    root.Children.Add(new TextBlock
    {
      Text = "Nur diese Menge wird ins Lager gebucht (auch mehr oder weniger als geplant).",
      Margin = new Thickness(16, 8, 16, 0),
      TextWrapping = TextWrapping.Wrap,
      Opacity = 0.85
    });
    root.Children.Add(input);
    root.Children.Add(buttons);

    var dialog = new Window
    {
      Title = $"Liefermenge — {order.OrderReference}",
      Owner = this,
      Content = root,
      SizeToContent = SizeToContent.WidthAndHeight,
      ResizeMode = ResizeMode.NoResize,
      WindowStartupLocation = WindowStartupLocation.CenterOwner,
      ShowInTaskbar = false,
      Background = Background,
      Foreground = Foreground
    };

    var accepted = false;
    ok.Click += (_, _) =>
    {
      accepted = true;
      dialog.DialogResult = true;
      dialog.Close();
    };
    cancel.Click += (_, _) =>
    {
      dialog.DialogResult = false;
      dialog.Close();
    };

    dialog.Loaded += (_, _) =>
    {
      input.Focus();
      input.SelectAll();
    };

    if (dialog.ShowDialog() != true || !accepted)
      return false;

    if (!int.TryParse(input.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out deliveredQuantity)
        && !int.TryParse(input.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out deliveredQuantity))
    {
      MessageBox.Show(this, "Bitte eine ganze Zahl eingeben.", "Liefermenge", MessageBoxButton.OK, MessageBoxImage.Warning);
      return false;
    }

    if (deliveredQuantity <= 0)
    {
      MessageBox.Show(this, "Bitte mindestens 1 gelieferte Stange eingeben.", "Liefermenge", MessageBoxButton.OK, MessageBoxImage.Warning);
      return false;
    }

    return true;
  }

  private void CompleteCut_Click(object sender, RoutedEventArgs e)
  {
    var order = GetSelectedOrder();
    if (order is null)
      return;

    var answer = MessageBox.Show(
      this,
      "Verbrauch aus dem Lager reservieren und Rohreste zurückbuchen?" + Environment.NewLine + Environment.NewLine
      + $"Auftrag: {order.OrderReference}",
      "Schnitt verbuchen",
      MessageBoxButton.YesNo,
      MessageBoxImage.Question);

    if (answer != MessageBoxResult.Yes)
      return;

    try
    {
      var (_, reservation) = PipeOrderService.CompleteCut(order.OrderReference);
      ReloadOrders();
      var summary = PipeOrderService.FormatCompleteSummary(reservation);
      MessageBox.Show(
        this,
        (string.IsNullOrWhiteSpace(summary) ? "Lager wurde aktualisiert." : summary),
        "Schnitt verbucht",
        MessageBoxButton.OK,
        MessageBoxImage.Information);
    }
    catch (Exception ex)
    {
      MessageBox.Show(this, ex.Message, "Schnitt verbuchen", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
  }

  private void ReloadOrders()
  {
    _orders.Clear();
    foreach (var order in PipeOrderStore.Load().OrderByDescending(item => item.UpdatedUtc))
      _orders.Add(PipeOrderListItem.From(order));

    UpdateActions();
  }

  private PipeOrderRecord? GetSelectedOrder()
  {
    if (OrdersGrid.SelectedItem is not PipeOrderListItem item)
    {
      MessageBox.Show(this, "Bitte zuerst einen Auftrag auswählen.", "Aufträge", MessageBoxButton.OK, MessageBoxImage.Information);
      return null;
    }

    return PipeOrderStore.FindByReference(item.OrderReference);
  }

  private void UpdateActions()
  {
    if (OrdersGrid.SelectedItem is not PipeOrderListItem item)
    {
      ReceiveMaterialButton.IsEnabled = false;
      CompleteCutButton.IsEnabled = false;
      DetailTextBlock.Text = "Auftrag auswählen.";
      return;
    }

    ReceiveMaterialButton.IsEnabled = item.Status == PipeOrderStatus.Ordered;
    CompleteCutButton.IsEnabled = !item.WarehouseBooked
      && item.Status is PipeOrderStatus.Ordered or PipeOrderStatus.MaterialReceived or PipeOrderStatus.Reserved;

    var details = $"{item.OrderReference} · {item.ProfileLabel} · {item.Material}";
    if (item.OrderedNewBarsCount > 0)
      details += Environment.NewLine + $"Geplant: {item.OrderedNewBarsCount} Stange(n)";
    if (item.ReceivedBarsCount > 0)
      details += Environment.NewLine + $"Geliefert: {item.ReceivedBarsCount} Stange(n)";

    if (item.WarehouseBooked)
      details += Environment.NewLine + "Lagerbuchung: abgeschlossen";
    else if (item.Status == PipeOrderStatus.Ordered)
      details += Environment.NewLine + "Nächster Schritt: Material eingetroffen (Liefermenge wählen), dann Schnitt verbuchen.";
    else if (item.Status == PipeOrderStatus.MaterialReceived)
      details += Environment.NewLine + "Nächster Schritt: Schnitt verbuchen.";

    DetailTextBlock.Text = details;
  }

  private sealed class PipeOrderListItem
  {
    public string OrderReference { get; init; } = string.Empty;
    public PipeOrderStatus Status { get; init; }
    public string StatusLabel { get; init; } = string.Empty;
    public string ProfileLabel { get; init; } = string.Empty;
    public string Material { get; init; } = string.Empty;
    public int OrderedNewBarsCount { get; init; }
    public int ReceivedBarsCount { get; init; }
    public bool WarehouseBooked { get; init; }
    public string UpdatedLocal { get; init; } = string.Empty;

    public static PipeOrderListItem From(PipeOrderRecord order) =>
      new()
      {
        OrderReference = order.OrderReference,
        Status = order.Status,
        StatusLabel = order.StatusLabel,
        ProfileLabel = order.ProfileLabel,
        Material = order.Material,
        OrderedNewBarsCount = order.OrderedNewBarsCount,
        ReceivedBarsCount = order.ReceivedBarsCount,
        WarehouseBooked = order.WarehouseBooked,
        UpdatedLocal = order.UpdatedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
      };
  }
}

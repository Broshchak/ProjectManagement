using System.Diagnostics;
using System.Windows.Input;
using WpfClient.Models;
using WpfClient.Services;

namespace WpfClient.ViewModels;

public sealed partial class MainViewModel
{
    private ProductListItem? _selectedProduct;

    private bool _isProductEditorOpen;

    private bool _isEditingProduct;

    private string? _productEditorError;

    private string _productSearchText = string.Empty;

    private bool _showOnlyLowStockProducts;

    private string _productName = string.Empty;

    private string _productCategory = string.Empty;

    private decimal _productPrice;

    private int _productQuantity;

    private bool _productIsActive = true;

    public ICommand ClearProductFiltersCommand { get; }

    public ICommand OpenProductPriceSearchCommand { get; }

    public ICommand OpenLowStockProductsCommand { get; }

    public ICommand BeginAddProductCommand { get; }

    public ICommand BeginEditProductCommand { get; }

    public ICommand SaveProductCommand { get; }

    public ICommand CancelProductEditCommand { get; }

    public ProductListItem? SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (_selectedProduct == value)
            {
                return;
            }

            if (IsProductEditorOpen)
            {
                CloseProductEditor();
            }

            _selectedProduct = value;
            OnPropertyChanged();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string ProductSearchText
    {
        get => _productSearchText;
        set
        {
            if (_productSearchText == value)
            {
                return;
            }

            _productSearchText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasProductFilters));
            ApplyProductFilters();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool ShowOnlyLowStockProducts
    {
        get => _showOnlyLowStockProducts;
        set
        {
            if (_showOnlyLowStockProducts == value)
            {
                return;
            }

            _showOnlyLowStockProducts = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasProductFilters));
            ApplyProductFilters();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool HasProductFilters =>
        !string.IsNullOrWhiteSpace(ProductSearchText) || ShowOnlyLowStockProducts;

    public string ProductFilterSummaryText => _allProducts.Count == FilteredProducts.Count
        ? T.Format("ShownAllProducts", FilteredProducts.Count)
        : T.Format("ShownProducts", FilteredProducts.Count, _allProducts.Count);

    public bool IsProductEditorOpen
    {
        get => _isProductEditorOpen;
        private set
        {
            if (_isProductEditorOpen == value)
            {
                return;
            }

            _isProductEditorOpen = value;
            OnPropertyChanged();
        }
    }

    public string ProductEditorTitle => _isEditingProduct ? T["ProductEditorEdit"] : T["ProductEditorNew"];

    public string? ProductEditorError
    {
        get => _productEditorError;
        private set
        {
            if (_productEditorError == value)
            {
                return;
            }

            _productEditorError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasProductEditorError));
        }
    }

    public string ProductName
    {
        get => _productName;
        set
        {
            if (_productName == value)
            {
                return;
            }

            _productName = value;
            OnPropertyChanged();
        }
    }

    public string ProductCategory
    {
        get => _productCategory;
        set
        {
            if (_productCategory == value)
            {
                return;
            }

            _productCategory = value;
            OnPropertyChanged();
        }
    }

    public decimal ProductPrice
    {
        get => _productPrice;
        set
        {
            if (_productPrice == value)
            {
                return;
            }

            _productPrice = value;
            OnPropertyChanged();
        }
    }

    public int ProductQuantity
    {
        get => _productQuantity;
        set
        {
            if (_productQuantity == value)
            {
                return;
            }

            _productQuantity = value;
            OnPropertyChanged();
        }
    }

    public bool ProductIsActive
    {
        get => _productIsActive;
        set
        {
            if (_productIsActive == value)
            {
                return;
            }

            _productIsActive = value;
            OnPropertyChanged();
        }
    }

    private void ApplyProductFilters()
    {
        IEnumerable<ProductListItem> filteredProducts = _allProducts;

        if (!string.IsNullOrWhiteSpace(ProductSearchText))
        {
            string query = ProductSearchText.Trim();
            filteredProducts = filteredProducts.Where(product =>
                product.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || product.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                || product.PriceText.Contains(query, StringComparison.OrdinalIgnoreCase)
                || product.ActiveText.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        if (ShowOnlyLowStockProducts)
        {
            filteredProducts = filteredProducts.Where(IsLowStockProduct);
        }

        ReplaceCollection(FilteredProducts, filteredProducts.ToList());

        if (SelectedProduct is not null && FilteredProducts.All(product => product.Id != SelectedProduct.Id))
        {
            SelectedProduct = FilteredProducts.FirstOrDefault();
        }

        OnPropertyChanged(nameof(ProductFilterSummaryText));
    }

    private void ClearProductFilters()
    {
        ProductSearchText = string.Empty;
        ShowOnlyLowStockProducts = false;
        ApplyProductFilters();
    }

    private void OpenProductPriceSearch()
    {
        if (SelectedProduct is null)
        {
            return;
        }

        string query = Uri.EscapeDataString($"site:hotline.ua/ua {SelectedProduct.Name} ціна");
        string url = $"https://www.google.com/search?q={query}";

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            ProductEditorError = T.Format("PriceSearchFailed", exception.Message);
        }
    }

    private void OpenLowStockProducts()
    {
        NavigationItem? productsItem = NavigationItems.FirstOrDefault(item => item.Key == "Products");
        if (productsItem is null)
        {
            return;
        }

        ProductSearchText = string.Empty;
        ShowOnlyLowStockProducts = true;
        SelectedItem = productsItem;
    }

    private static bool IsLowStockProduct(ProductListItem product)
    {
        return product.IsActive && product.Quantity <= 5;
    }

    private void BeginAddProduct()
    {
        _isEditingProduct = false;
        ProductName = string.Empty;
        ProductCategory = string.Empty;
        ProductPrice = 1m;
        ProductQuantity = 0;
        ProductIsActive = true;
        ProductEditorError = null;
        IsProductEditorOpen = true;
        OnPropertyChanged(nameof(ProductEditorTitle));
    }

    private void BeginEditProduct()
    {
        if (SelectedProduct is null)
        {
            ProductEditorError = T["ProductToEditRequired"];
            return;
        }

        _isEditingProduct = true;
        ProductName = SelectedProduct.Name;
        ProductCategory = SelectedProduct.Category;
        ProductPrice = SelectedProduct.Price;
        ProductQuantity = SelectedProduct.Quantity;
        ProductIsActive = SelectedProduct.IsActive;
        ProductEditorError = null;
        IsProductEditorOpen = true;
        OnPropertyChanged(nameof(ProductEditorTitle));
    }

    private bool _isProductSaving;

    private async Task SaveProductAsync()
    {
        if (!CanManageProducts || _isProductSaving || !ValidateProductForm())
        {
            return;
        }

        int session = _sessionVersion;
        _isProductSaving = true;
        ProductSaveRequest request = new()
        {
            Name = ProductName.Trim(),
            CategoryName = ProductCategory.Trim(),
            Price = ProductPrice,
            Quantity = ProductQuantity,
            IsActive = ProductIsActive
        };

        try
        {
            ProductListItem savedProduct = _isEditingProduct && SelectedProduct is not null
                ? await _apiClient.UpdateProductAsync(SelectedProduct.Id, request)
                : await _apiClient.CreateProductAsync(request);

            if (session != _sessionVersion || !IsAuthenticated) return;
            InvalidateReports();
            ProductListItem? existingProduct = Products.FirstOrDefault(product => product.Id == savedProduct.Id);
            if (existingProduct is not null)
            {
                existingProduct.Name = savedProduct.Name;
                existingProduct.Category = savedProduct.Category;
                existingProduct.Price = savedProduct.Price;
                existingProduct.CurrencyCode = savedProduct.CurrencyCode;
                existingProduct.Quantity = savedProduct.Quantity;
                existingProduct.IsActive = savedProduct.IsActive;
            }
            else
            {
                Products.Add(savedProduct);
            }

            ProductListItem? existingCatalogProduct = _allProducts.FirstOrDefault(product => product.Id == savedProduct.Id);
            if (existingCatalogProduct is not null)
            {
                existingCatalogProduct.Name = savedProduct.Name;
                existingCatalogProduct.Category = savedProduct.Category;
                existingCatalogProduct.Price = savedProduct.Price;
                existingCatalogProduct.CurrencyCode = savedProduct.CurrencyCode;
                existingCatalogProduct.Quantity = savedProduct.Quantity;
                existingCatalogProduct.IsActive = savedProduct.IsActive;
            }
            else
            {
                _allProducts.Add(savedProduct);
            }

            SelectedProduct = Products.FirstOrDefault(product => product.Id == savedProduct.Id) ?? savedProduct;
            ApplyProductFilters();
            Summary = BuildReportSummary(_allOrders, _allProducts);
            CloseProductEditor();
            if (CanViewReports) await LoadDashboardSummaryAsync(session);
        }
        catch (Exception exception)
        {
            ProductEditorError = T.Format("ProductSaveFailed", exception.Message);
        }
        finally { _isProductSaving = false; }
    }

    private bool ValidateProductForm()
    {
        if (string.IsNullOrWhiteSpace(ProductName))
        {
            ProductEditorError = T["ProductNameRequired"];
            return false;
        }

        if (string.IsNullOrWhiteSpace(ProductCategory))
        {
            ProductEditorError = T["ProductCategoryRequired"];
            return false;
        }

        if (ProductPrice <= 0)
        {
            ProductEditorError = T["ProductPricePositive"];
            return false;
        }

        if (ProductQuantity < 0)
        {
            ProductEditorError = T["QuantityNotNegative"];
            return false;
        }

        ProductEditorError = null;
        return true;
    }

    private void CloseProductEditor()
    {
        ProductEditorError = null;
        IsProductEditorOpen = false;
    }
}

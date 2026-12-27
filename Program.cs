using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDbContext<ShopDb>(options => options.UseSqlite("Data Source=shop.db"));
builder.Services.AddAuthentication();

var app = builder.Build();
app.UseSwagger(); app.UseSwaggerUI();
//Создаём базу, стартовые товары и админа
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
    db.Database.EnsureCreated();
    if (!db.Products.Any())
    {
        db.Products.AddRange(
            new ProductDb { Id = 1, Name = "Apple", Price = 30, Category = "Fruits" },
            new ProductDb { Id = 2, Name = "Milk", Price = 80, Category = "Dairy" },
            new ProductDb { Id = 3, Name = "Bread", Price = 45, Category = "Bakery" },
            new ProductDb { Id = 4, Name = "Cheese", Price = 120, Category = "Dairy" });
        db.SaveChanges();
    }
    if (!db.Users.Any(u => u.Username == "admin"))
    {
        db.Users.Add(new UserDb { Username = "admin", Password = "admin123", IsAdmin = true }); db.SaveChanges();
    }
}
//Товары
app.MapGet("/products", (string? search, string? category, ShopDb db) =>
{
    var result = db.Products.AsEnumerable();

    if (!string.IsNullOrEmpty(search))result = result.Where(p => p.Name.ToLower().Contains(search.ToLower()));
        if (!string.IsNullOrEmpty(category)) result = result.Where(p => p.Category == category);

    return Results.Ok(result.ToList());
});

app.MapPost("/products", (ProductDto dto, string? token, ShopDb db) =>
{
    var user = GetUser(token, db);
    if (user == null) return Results.Unauthorized();
    if (!user.IsAdmin) return Results.Forbid();

    var product = new ProductDb { Name = dto.Name, Price = dto.Price, Category = dto.Category };
    db.Products.Add(product);
    db.SaveChanges();
    return Results.Created($"/products/{product.Id}", product);
});

app.MapDelete("/products/{id}", (int id, string? token, ShopDb db) =>
{
    var user = GetUser(token, db);
    if (user == null) return Results.Unauthorized(); if (!user.IsAdmin) return Results.StatusCode(403);

    var product = db.Products.Find(id); if (product == null) return Results.NotFound(new { message = "Product not found" });

    db.Products.Remove(product);
    db.SaveChanges();
    return Results.Ok(new { message = $"Deleted: {product.Name}" });
});
//Корзина
app.MapPost("/cart", (int productId, ShopDb db) =>
{
    var product = db.Products.Find(productId);
    if (product == null) return Results.NotFound(new { message = "Product not found" });

    db.CartItems.Add(new CartItemDb { ProductId = productId });
    db.SaveChanges();
    return Results.Ok(new { message = $"Added: {product.Name}" });
});

app.MapGet("/cart", (ShopDb db) =>
{
    var items = db.CartItems.ToList();

    var products = new List<ProductDb>();
    foreach (var item in items)
    {
        var product = db.Products.Find(item.ProductId); if (product != null) products.Add(product);
    }

    var total = products.Sum(p => p.Price);
    return Results.Ok(new { items = products, total });
});

app.MapDelete("/cart/{id}", (int id, ShopDb db) =>
{
    var item = db.CartItems.FirstOrDefault(c => c.ProductId == id);
    if (item == null) return Results.NotFound(new { message = "Product not found in cart" });

    db.CartItems.Remove(item);
    db.SaveChanges();
    return Results.Ok(new { message = "Removed" });
});
//Заказы
app.MapPost("/orders", (string? token, ShopDb db) =>
{
    var user = GetUser(token, db);
    if (user == null) return Results.Unauthorized();

    var cartItems = db.CartItems.ToList();
    if (cartItems.Count == 0) return Results.BadRequest(new { message = "Cart is empty" });

    var products = new List<ProductDb>();
    foreach (var item in cartItems)
    {
        var product = db.Products.Find(item.ProductId);
        if (product != null) products.Add(product);
    }

    var order = new OrderDb
    {
        Items = string.Join(", ", products.Select(p => p.Name)),
        Total = products.Sum(p => p.Price),
        Username = user.Username
    };

    db.Orders.Add(order);
    db.CartItems.RemoveRange(cartItems);
    db.SaveChanges();

    return Results.Created($"/orders/{order.Id}", new { orderId = order.Id, items = order.Items, total = order.Total });
});

app.MapGet("/orders", (string? token, ShopDb db) =>
{
    var user = GetUser(token, db);
    if (user == null) return Results.Unauthorized();

    return Results.Ok(db.Orders.Where(o => o.Username == user.Username).ToList());
});
//Регистрация и вход
app.MapPost("/register", (UserDto dto, ShopDb db) =>
{
    if (string.IsNullOrEmpty(dto.Username) || string.IsNullOrEmpty(dto.Password))
        return Results.BadRequest(new { message = "Enter username and password" });

    if (db.Users.Any(u => u.Username == dto.Username))
        return Results.Conflict(new { message = $"Username {dto.Username} is already taken" });

    db.Users.Add(new UserDb { Username = dto.Username, Password = dto.Password });
    db.SaveChanges();
    return Results.Ok(new { message = $"User {dto.Username} registered!" });
});

app.MapPost("/login", (UserDto dto, ShopDb db) =>
{
    var user = db.Users.FirstOrDefault(u => u.Username == dto.Username && u.Password == dto.Password);
    if (user == null)
        return Results.Unauthorized();

    var token = Guid.NewGuid().ToString();
    db.Tokens.Add(new TokenDb { Token = token, Username = user.Username });
    db.SaveChanges();
    return Results.Ok(new { token });
});
//Вспомогательная функция: находит пользователя по токену
static UserDb? GetUser(string? token, ShopDb db)
{
    if (string.IsNullOrEmpty(token)) return null;

    var tokenRow = db.Tokens.FirstOrDefault(t => t.Token == token);
    if (tokenRow == null) return null; return db.Users.FirstOrDefault(u => u.Username == tokenRow.Username);
}
app.Run();
//Классы: строки таблиц базы данных
class ProductDb
{
    public int Id { get; set; }  public string Name { get; set; } = "";
    public decimal Price { get; set; }  public string Category { get; set; } = "";
}
class UserDb
{
    public int Id { get; set; } public string Username { get; set; } = "";
    public string Password { get; set; } = ""; public bool IsAdmin { get; set; }
}
class OrderDb
{
    public int Id { get; set; }  public string Items { get; set; } = "";
    public decimal Total { get; set; }  public string Username { get; set; } = "";
}
class CartItemDb
{
    public int Id { get; set; } public int ProductId { get; set; }
}
class TokenDb
{
    public int Id { get; set; } public string Token { get; set; } = "";
    public string Username { get; set; } = "";
}
//Тела запросов
class ProductDto
{
    public string Name { get; set; } = "";  public decimal Price { get; set; }
    public string Category { get; set; } = "";
}
class UserDto
{
    public string Username { get; set; } = ""; public string Password { get; set; } = "";
}
//База данных
class ShopDb : DbContext
{
    public DbSet<ProductDb> Products { get; set; } public DbSet<UserDb> Users { get; set; }
    public DbSet<OrderDb> Orders { get; set; } public DbSet<CartItemDb> CartItems { get; set; }
    public DbSet<TokenDb> Tokens { get; set; } public ShopDb(DbContextOptions<ShopDb> options) : base(options) { }
}

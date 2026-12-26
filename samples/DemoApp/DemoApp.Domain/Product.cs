// Copyright © Erickson Lopez. MIT License.
using System;

namespace DemoApp.Domain;

public class Product
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public DateTime CreatedAt { get; set; }
}



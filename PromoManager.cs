
namespace PromoManager.Domain.Enums;
public enum CouponKind { PERCENT, FIXED }

namespace PromoManager.Domain.Entities;
using PromoManager.Domain.Enums;

public sealed class Coupon
{
    public Guid Id { get; private set; }
    public string Code { get; private set; }
    public CouponKind Kind { get; private set; }
    public decimal Amount { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public string? LastNotification { get; private set; }

    private Coupon() { }

    public static Coupon Create(string code, CouponKind kind, decimal amount, DateTime now, DateTime? expiresAt = null)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("Code is required");
        code = code.Trim().ToUpperInvariant();

        if (kind == CouponKind.PERCENT && (amount <= 0 || amount > 100))
            throw new ArgumentException("Percent must be between 1 and 100");

        if (kind == CouponKind.FIXED && amount <= 0)
            throw new ArgumentException("Fixed amount must be > 0");

        return new Coupon
        {
            Id = Guid.NewGuid(),
            Code = code,
            Kind = kind,
            Amount = amount,
            IsActive = true,
            CreatedAt = now,
            ExpiresAt = expiresAt
        };
    }

    public bool Deactivate()
    {
        if (!IsActive)
        {
            LastNotification = "AlreadyInactive";
            return false;
        }
        IsActive = false;
        LastNotification = "Deactivated";
        return true;
    }

    public (bool valid, string? reason) Validate(DateTime now)
    {
        if (!IsActive) return (false, "Inactive");
        if (ExpiresAt.HasValue && ExpiresAt.Value < now) return (false, "Expired");
        return (true, null);
    }
}

namespace PromoManager.Domain.Interfaces;
using PromoManager.Domain.Entities;

public interface ICouponReader
{
    Task<Coupon?> GetByCodeAsync(string code);
    Task<IEnumerable<Coupon>> ListAsync();
}

public interface ICouponWriter
{
    Task AddAsync(Coupon coupon);
    Task<bool> DeleteByCodeAsync(string code);
}

namespace PromoManager.Domain.Services;
public interface IDateTimeProvider { DateTime Now { get; } }

namespace PromoManager.Application.DTOs;
using PromoManager.Domain.Enums;

public record CouponDto(Guid Id, string Code, CouponKind Kind, decimal Amount, bool IsActive, DateTime CreatedAt, DateTime? ExpiresAt);

namespace PromoManager.Application.Requests;
public sealed class CreateCouponRequest
{
    public string Kind { get; init; } = null!;
    public decimal Amount { get; init; }
    public DateTime? ExpiresAt { get; init; }
}

namespace PromoManager.Application.Mappers;
using PromoManager.Domain.Entities;
using PromoManager.Application.DTOs;

public static class CouponMapper
{
    public static CouponDto ToDto(Coupon c) => new(c.Id, c.Code, c.Kind, c.Amount, c.IsActive, c.CreatedAt, c.ExpiresAt);
}

namespace PromoManager.Application.Interfaces;
using PromoManager.Application.DTOs;
using PromoManager.Application.Requests;

public interface ICouponAppService
{
    Task<CouponDto> CreateAsync(CreateCouponRequest request);
    Task<IEnumerable<CouponDto>> ListAsync();
    Task<CouponDto?> GetByCodeAsync(string code);
    Task<(bool changed, string? note)> DeactivateAsync(string code);
    Task<bool> DeleteAsync(string code);
    Task<(bool valid, string? reason)> ValidateAsync(string code);
}

namespace PromoManager.Application.Services;
using PromoManager.Application.Interfaces;
using PromoManager.Application.Requests;
using PromoManager.Application.DTOs;
using PromoManager.Application.Mappers;
using PromoManager.Domain.Entities;
using PromoManager.Domain.Enums;
using PromoManager.Domain.Interfaces;
using PromoManager.Domain.Services;

public class CouponAppService : ICouponAppService
{
    private readonly ICouponReader _reader;
    private readonly ICouponWriter _writer;
    private readonly IDateTimeProvider _clock;

    public CouponAppService(ICouponReader reader, ICouponWriter writer, IDateTimeProvider clock)
    {
        _reader = reader;
        _writer = writer;
        _clock = clock;
    }

    public async Task<CouponDto> CreateAsync(CreateCouponRequest request)
    {
        if (!Enum.TryParse<CouponKind>(request.Kind, true, out var kind))
            throw new ArgumentException("Invalid kind: must be PERCENT or FIXED");

        var code = Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
        var coupon = Coupon.Create(code, kind, request.Amount, _clock.Now, request.ExpiresAt);
        await _writer.AddAsync(coupon);
        return CouponMapper.ToDto(coupon);
    }

    public async Task<IEnumerable<CouponDto>> ListAsync()
    {
        var all = await _reader.ListAsync();
        return all.Select(CouponMapper.ToDto);
    }

    public async Task<CouponDto?> GetByCodeAsync(string code)
    {
        var c = await _reader.GetByCodeAsync(code);
        return c is null ? null : CouponMapper.ToDto(c);
    }

    public async Task<(bool changed, string? note)> DeactivateAsync(string code)
    {
        var c = await _reader.GetByCodeAsync(code);
        if (c == null) return (false, "NotFound");
        var changed = c.Deactivate();
        return (changed, c.LastNotification);
    }

    public async Task<bool> DeleteAsync(string code) => await _writer.DeleteByCodeAsync(code);

    public async Task<(bool valid, string? reason)> ValidateAsync(string code)
    {
        var c = await _reader.GetByCodeAsync(code);
        if (c == null) return (false, "NotFound");
        return c.Validate(_clock.Now);
    }
}
namespace PromoManager.API.Controllers;
using Microsoft.AspNetCore.Mvc;
using PromoManager.Application.Interfaces;
using PromoManager.Application.Requests;
using PromoManager.Application.DTOs;

[ApiController]
[Route("api/[controller]")]
public class CouponsController : ControllerBase
{
    private readonly ICouponAppService _service;
    public CouponsController(ICouponAppService service) => _service = service;

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateCouponRequest req)
    {
        try
        {
            var dto = await _service.CreateAsync(req);
            return CreatedAtAction(nameof(GetByCode), new { code = dto.Code }, dto);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet]
    public async Task<IEnumerable<CouponDto>> List() => await _service.ListAsync();

    [HttpGet("{code}")]
    public async Task<IActionResult> GetByCode(string code)
    {
        var c = await _service.GetByCodeAsync(code);
        if (c == null) return NotFound();
        return Ok(c);
    }

    [HttpPost("{code}/deactivate")]
    public async Task<IActionResult> Deactivate(string code)
    {
        var (changed, note) = await _service.DeactivateAsync(code);
        if (note == "NotFound") return NotFound();
        if (!changed) return BadRequest(new { message = note });
        return Ok(new { message = note });
    }

    [HttpDelete("{code}")]
    public async Task<IActionResult> Delete(string code)
    {
        var deleted = await _service.DeleteAsync(code);
        if (!deleted) return NotFound();
        return NoContent();
    }

    [HttpGet("{code}/validate")]
    public async Task<IActionResult> Validate(string code)
    {
        var (valid, reason) = await _service.ValidateAsync(code);
        return Ok(new { valid, reason });
    }
}

using PromoManager.Application.Interfaces;
using PromoManager.Application.Services;
using PromoManager.Domain.Interfaces;
using PromoManager.Domain.Services;
using PromoManager.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<ICouponReader, InMemoryCouponRepository>();
builder.Services.AddSingleton<ICouponWriter, InMemoryCouponRepository>();
builder.Services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
builder.Services.AddScoped<ICouponAppService, CouponAppService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.MapControllers();
app.Run();

namespace PromoManager.Infrastructure;
using PromoManager.Domain.Entities;
using PromoManager.Domain.Interfaces;
using PromoManager.Domain.Services;

public class InMemoryCouponRepository : ICouponReader, ICouponWriter
{
    private readonly List<Coupon> _store = new();
    private readonly object _lock = new();

    public Task AddAsync(Coupon c)
    {
        lock (_lock) _store.Add(c);
        return Task.CompletedTask;
    }

    public Task<Coupon?> GetByCodeAsync(string code)
    {
        lock (_lock)
        {
            var found = _store.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(found);
        }
    }

    public Task<IEnumerable<Coupon>> ListAsync()
    {
        lock (_lock)
        {
            return Task.FromResult(_store.AsEnumerable());
        }
    }

    public Task<bool> DeleteByCodeAsync(string code)
    {
        lock (_lock)
        {
            var c = _store.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (c == null) return Task.FromResult(false);
            _store.Remove(c);
            return Task.FromResult(true);
        }
    }
}

public class SystemDateTimeProvider : IDateTimeProvider
{
    public DateTime Now => DateTime.UtcNow;
}


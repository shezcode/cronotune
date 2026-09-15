using Microsoft.EntityFrameworkCore;

namespace Hitster.Infrastructure.Persistence;

// The audit trail and catalogue store (docs/adr/0001-in-memory-authority.md): live game state never lives here.
public class HitsterDbContext(DbContextOptions<HitsterDbContext> options) : DbContext(options);

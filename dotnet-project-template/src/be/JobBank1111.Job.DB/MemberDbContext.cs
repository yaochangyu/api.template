using Microsoft.EntityFrameworkCore;

namespace JobBank1111.Job.DB;

public class MemberDbContext : DbContext
{
    public MemberDbContext(DbContextOptions<MemberDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Member> Members { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
#if USE_POSTGRES
        // 使用非決定性 ICU 不分大小寫定序，使 Email 唯一索引與相等比對不分大小寫；
        // 若未來需對 Email 使用 LIKE 且環境低於 PostgreSQL 18，須於查詢加上 COLLATE "default"
        modelBuilder.HasCollation("case_insensitive", locale: "und-u-ks-level2", provider: "icu", deterministic: false);

#endif
        modelBuilder.Entity<Member>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("Member_pk");

            entity.ToTable("Member");

            entity.HasIndex(e => e.Email, "UX_Member_Email").IsUnique();
            entity.HasIndex(e => e.SequenceId, "UX_Member_SequenceId").IsUnique();

            entity.Property(e => e.Id)
                .HasMaxLength(50)
                .IsUnicode(false);
            entity.Property(e => e.ChangedBy).HasMaxLength(20);
            entity.Property(e => e.CreatedBy).HasMaxLength(50);
            entity.Property(e => e.Email)
                .HasMaxLength(50)
                .IsUnicode(false);
#if USE_POSTGRES
            entity.Property(e => e.Email).UseCollation("case_insensitive");
#endif
            entity.Property(e => e.Name).HasMaxLength(20);
            entity.Property(e => e.SequenceId).ValueGeneratedOnAdd();
        });
    }
}

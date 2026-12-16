using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Infrastructure.Data.Config.RotationPlan;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using RotationPlan = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlan;
using RotationPlanEntry = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationPlanEntry;
using RotationRule = global::EdgIQ.MurimiOS.Domain.RotationPlan.RotationRule;

internal static class RotationPlanConfiguration
{
    internal static void Configure(ModelBuilder modelBuilder, PlatformDbContext context)
    {
        var rule = modelBuilder.Entity<RotationRule>();
        rule.ToTable("rotation_rules", "planning");
        context.ConfigureTenantEntity(rule);
        rule.Property(x => x.Name).HasMaxLength(160);
        rule.Property(x => x.Subject).HasMaxLength(120);
        rule.Property(x => x.FollowingSubject).HasMaxLength(120);
        rule.Property(x => x.Notes).HasMaxLength(1_000);
        rule.Property(x => x.CreatedBy).HasMaxLength(240);
        rule.Property(x => x.EndedBy).HasMaxLength(240);
        rule.HasIndex(x => new { x.TenantId, x.RuleId, x.RuleVersion }).IsUnique();
        rule.HasIndex(x => new { x.TenantId, x.RuleId }).IsUnique().HasFilter("status = 1")
            .HasDatabaseName("ix_rotation_rules_tenant_id_rule_id_active");

        var plan = modelBuilder.Entity<RotationPlan>();
        plan.ToTable("rotation_plans", "planning");
        context.ConfigureTenantEntity(plan);
        plan.Property(x => x.Name).HasMaxLength(200);
        plan.Property(x => x.CreatedBy).HasMaxLength(240);
        plan.Property(x => x.ApprovedBy).HasMaxLength(240);
        plan.HasIndex(x => new { x.TenantId, x.PlanningGroupId, x.Revision }).IsUnique();
        plan.HasIndex(x => new { x.TenantId, x.FarmId, x.Status });
        plan.HasOne<Farm>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FarmId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        plan.HasOne<RotationPlan>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PreviousPlanId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        plan.HasOne<RotationPlan>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SupersededByPlanId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var entry = modelBuilder.Entity<RotationPlanEntry>();
        entry.ToTable("rotation_plan_entries", "planning");
        context.ConfigureTenantEntity(entry);
        entry.Property(x => x.Crop).HasMaxLength(120);
        entry.Property(x => x.Notes).HasMaxLength(1_000);
        entry.Ignore(x => x.IsFallow);
        entry.HasIndex(x => new { x.TenantId, x.PlanId, x.FieldId, x.SeasonId }).IsUnique();
        entry.HasOne<RotationPlan>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.PlanId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        entry.HasOne<FarmField>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.FieldId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        entry.HasOne<GrowingSeason>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SeasonId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

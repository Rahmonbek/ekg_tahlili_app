using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using EkgAnalyzerApi.Models;

namespace EkgAnalyzerApi.Data
{
    public class MedDataDB : DbContext
    {
        public MedDataDB(DbContextOptions<MedDataDB> options)
            : base(options)
        {
        }
        public DbSet<VerificationCode> VerificationCodes { get; set; }
        public DbSet<AccountSyncMeta> AccountSyncMeta { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<Role> Roles { get; set; }
        public DbSet<Regions> Regions { get; set; }
        public DbSet<Districts> Districts { get; set; }
        public DbSet<SmadAnalyses> SmadAnalyses { get; set; }
        public DbSet<HolterAnalyses> HolterAnalyses { get; set; }
        public DbSet<MedicalDiagnoses> MedicalDiagnose { get; set; }

        public DbSet<Doctor> Doctors { get; set; }
        public DbSet<DoctorPosition> DoctorPositions { get; set; }

        public DbSet<Position> Positions { get; set; }
        public DbSet<ClinicPhoneNumber> ClinicPhoneNumbers { get; set; }
        public DbSet<Clinic> Clinics { get; set; }
        public DbSet<LabAnalyses> LabAnalyse { get; set; }
        public DbSet<ECGAnalyses> ECGAnalyse { get; set; }
        public DbSet<ECGAnalyseDoctors> ECGAnalyseDoctor { get; set; }
        public DbSet<LabAnalyseDoctors> LabAnalyseDoctor { get; set; }
        public DbSet<SmadAnalyseDoctors> SmadAnalyseDoctor { get; set; }
        public DbSet<HolterAnalyseDoctors> HolterAnalyseDoctor { get; set; }
        public DbSet<ECGAnalyseComplaints> ECGAnalyseComplaint { get; set; }
        public DbSet<LabAnalyseCategories> LabAnalyseCategories { get; set; }
        public DbSet<LabAnalysisFile> LabAnalysisFiles { get; set; }
        public DbSet<LabAnalysisValue> LabAnalysisValues { get; set; }
        public DbSet<ClinicDetail> ClinicDetails { get; set; }
        public DbSet<Patcient> Patcients { get; set; }
        public DbSet<Complaints> Complaints { get; set; }
        public DbSet<LabCategories> LabCategories { get; set; }
        public DbSet<LabValueTypes> LabValueTypes { get; set; }
        public DbSet<LabBigCategories> LabBigCategories { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<ParasitologyAnalyses> ParasitologyAnalyses { get; set; }
        public DbSet<ParasitologyAnalysisDoctors> ParasitologyAnalysisDoctors { get; set; }
        public DbSet<ParasitologyResults> ParasitologyResults { get; set; }
        public DbSet<AnalysisDiagnosis> AnalysisDiagnoses { get; set; }
        public DbSet<CombinedAnalysis> CombinedAnalyses { get; set; }
        public DbSet<CombinedAnalysisItem> CombinedAnalysisItems { get; set; }

        // Statsionardan chiqarish epikrizi (vipiska)
        public DbSet<DischargeSummary> DischargeSummaries { get; set; }
        public DbSet<DischargeSummaryItem> DischargeSummaryItems { get; set; }
        public DbSet<DischargeSummaryComplaint> DischargeSummaryComplaints { get; set; }
        public DbSet<DischargeSummaryConsultation> DischargeSummaryConsultations { get; set; }
        public DbSet<DischargeSummaryPrescription> DischargeSummaryPrescriptions { get; set; }
        // Tariflar va to'lovlar (migratsiya `20261126000000_Billing`)
        public DbSet<BillingPlan> BillingPlans { get; set; }
        public DbSet<ClinicBillingAccount> ClinicBillingAccounts { get; set; }
        public DbSet<ClinicSubscription> ClinicSubscriptions { get; set; }
        public DbSet<BillingOrder> BillingOrders { get; set; }
        public DbSet<ClickTransaction> ClickTransactions { get; set; }
        public DbSet<BillingTransaction> BillingTransactions { get; set; }
        public DbSet<BillingUsage> BillingUsages { get; set; }
        // Online do'kon buyurtmalari (migratsiya `20261126100000_ShopOrders`)
        public DbSet<ShopOrder> ShopOrders { get; set; }

        public DbSet<VideoCallSession> VideoCallSessions { get; set; }
        public DbSet<VideoConference> VideoConferences { get; set; }
        public DbSet<VideoConferenceParticipant> VideoConferenceParticipants { get; set; }

        // Online Konsultatsiya
        public DbSet<ConsultantInvitation> ConsultantInvitations { get; set; }
        public DbSet<ClinicConsultant> ClinicConsultants { get; set; }
        public DbSet<ConsultantPriceHistory> ConsultantPriceHistories { get; set; }
        public DbSet<Consultation> Consultations { get; set; }
        public DbSet<ConsultationAnalysis> ConsultationAnalyses { get; set; }
        public DbSet<ConsultationConclusion> ConsultationConclusions { get; set; }

        public override int SaveChanges()
        {
            ApplyTimestamps();
            return base.SaveChanges();
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            ApplyTimestamps();
            return await base.SaveChangesAsync(cancellationToken);
        }

        private void ApplyTimestamps()
        {
            var timestampedEntities = ChangeTracker.Entries()
                .Where(e => e.Entity is ITimestamped &&
                            (e.State == EntityState.Added || e.State == EntityState.Modified));

            foreach (var entry in timestampedEntities)
            {
                var entity = (ITimestamped)entry.Entity;
                entity.UpdatedAt = DateTime.UtcNow;

                if (entry.State == EntityState.Added)
                    entity.CreatedAt = DateTime.UtcNow;
            }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // ── Yumshoq o'chirish (T-027) ────────────────────────────────────
            // Global filtr: o'chirilgan tahlillar HAR QANDAY so'rovdan avtomatik
            // chiqarib tashlanadi. Shu tufayli o'nlab mavjud so'rovlarga qo'lda
            // `Where(x => x.DeletedAt == null)` qo'shish shart emas va yangi
            // so'rov yozganda uni unutib qo'yish xavfi yo'q.
            //
            // O'chirilganlarni ko'rish kerak bo'lsa — `.IgnoreQueryFilters()`.
            modelBuilder.Entity<ECGAnalyses>().HasQueryFilter(x => x.DeletedAt == null);
            modelBuilder.Entity<LabAnalyses>().HasQueryFilter(x => x.DeletedAt == null);
            modelBuilder.Entity<HolterAnalyses>().HasQueryFilter(x => x.DeletedAt == null);
            modelBuilder.Entity<SmadAnalyses>().HasQueryFilter(x => x.DeletedAt == null);
            modelBuilder.Entity<MedicalDiagnoses>().HasQueryFilter(x => x.DeletedAt == null);

            // Bog'lovchi jadvallar ham asosiy yozuv bilan birga yashirilishi kerak,
            // aks holda EF ogohlantirish beradi va o'chirilgan tahlilning
            // shifokorlari alohida so'rovlarda ko'rinib qolishi mumkin.
            modelBuilder.Entity<ECGAnalyseDoctors>().HasQueryFilter(x => x.ECGAnalyse.DeletedAt == null);
            modelBuilder.Entity<LabAnalyseDoctors>().HasQueryFilter(x => x.LabAnalyse.DeletedAt == null);
            modelBuilder.Entity<HolterAnalyseDoctors>().HasQueryFilter(x => x.HolterAnalyse.DeletedAt == null);
            modelBuilder.Entity<SmadAnalyseDoctors>().HasQueryFilter(x => x.SmadAnalyse.DeletedAt == null);
            modelBuilder.Entity<ECGAnalyseComplaints>().HasQueryFilter(x => x.ECGAnalyse.DeletedAt == null);
            modelBuilder.Entity<LabAnalyseCategories>().HasQueryFilter(x => x.LabAnalyse.DeletedAt == null);
            modelBuilder.Entity<LabAnalysisFile>().HasQueryFilter(x => x.LabAnalysis.DeletedAt == null);
            modelBuilder.Entity<LabAnalysisValue>().HasQueryFilter(x => x.LabAnalysis.DeletedAt == null);

            // Laboratoriya qiymatlari (har bir ko'rsatkich — qator). Jadval va
            // indekslar migratsiyada (`20261101000000_LabAnalysisValues`) SQL bilan
            // yaratilgan; bu yerda faqat EF modeli ularga moslanadi.
            modelBuilder.Entity<LabAnalysisValue>(e =>
            {
                e.HasIndex(x => new { x.LabAnalysisId, x.ValueTypeId })
                    .IsUnique()
                    .HasDatabaseName("ux_lab_analysis_values_analysis_type");
                e.HasIndex(x => new { x.ValueTypeId, x.MeasuredAt })
                    .HasDatabaseName("ix_lab_analysis_values_type_date");
                e.HasIndex(x => new { x.PatientId, x.ValueTypeId, x.MeasuredAt })
                    .HasDatabaseName("ix_lab_analysis_values_patient_type_date");
                e.HasOne(x => x.LabAnalysis)
                    .WithMany(a => a.Values)
                    .HasForeignKey(x => x.LabAnalysisId)
                    .OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.ValueType)
                    .WithMany()
                    .HasForeignKey(x => x.ValueTypeId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            modelBuilder.Entity<LabValueTypes>()
                .HasIndex(x => x.ColumnName)
                .IsUnique()
                .HasDatabaseName("ux_lab_value_types_column_name");

            // User - Doctor (1:1)
            modelBuilder.Entity<User>()
                .HasOne(u => u.Doctor)
                .WithOne(d => d.User)
                .HasForeignKey<Doctor>(d => d.UserId);

            // Doctor - DoctorPosition (1:n)
            modelBuilder.Entity<DoctorPosition>()
                .HasOne(dp => dp.Doctor)
                .WithMany(d => d.DoctorPositions)
                .HasForeignKey(dp => dp.DoctorId);

            // Position -> DoctorPosition (1:n)
            modelBuilder.Entity<DoctorPosition>()
                .HasOne(dp => dp.Position)
                .WithMany(p => p.DoctorPositions)
                .HasForeignKey(dp => dp.PositionId);

            // User - Clinic (n:1)
            modelBuilder.Entity<User>()
                .HasOne(u => u.Clinic)
                .WithMany(c => c.Users)
                .HasForeignKey(u => u.ClinicId);

            // Clinic - ClinicDetail (1:1)
            modelBuilder.Entity<Clinic>()
                .HasOne(c => c.ClinicDetail)
                .WithOne()
                .HasForeignKey<ClinicDetail>(cd => cd.ClinicId);

            // AnalysisDiagnosis — composite index
            modelBuilder.Entity<AnalysisDiagnosis>()
                .HasIndex(d => new { d.AnalysisType, d.AnalysisId });

            // Kompleks (ko'p tahlilli) AI xulosasi
            modelBuilder.Entity<CombinedAnalysis>()
                .HasIndex(c => c.PatientId);

            modelBuilder.Entity<CombinedAnalysis>()
                .HasIndex(c => c.SourceFingerprint);

            modelBuilder.Entity<CombinedAnalysis>()
                .HasOne(c => c.Patient)
                .WithMany()
                .HasForeignKey(c => c.PatientId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<CombinedAnalysis>()
                .HasOne(c => c.CreatedDoctor)
                .WithMany()
                .HasForeignKey(c => c.CreatedDoctorId)
                .OnDelete(DeleteBehavior.Restrict);

            // Tarkib xulosa bilan birga o'chadi
            modelBuilder.Entity<CombinedAnalysisItem>()
                .HasOne(i => i.CombinedAnalysis)
                .WithMany(c => c.Items)
                .HasForeignKey(i => i.CombinedAnalysisId)
                .OnDelete(DeleteBehavior.Cascade);

            // "Bu tahlil qaysi kompleks xulosalarga kirgan?" so'rovi uchun
            modelBuilder.Entity<CombinedAnalysisItem>()
                .HasIndex(i => new { i.AnalysisType, i.AnalysisId });

            // Bitta xulosada bitta tahlil ikki marta bo'lmasin
            modelBuilder.Entity<CombinedAnalysisItem>()
                .HasIndex(i => new { i.CombinedAnalysisId, i.AnalysisType, i.AnalysisId })
                .IsUnique();

            // ── Vipiska (statsionardan chiqarish epikrizi) ──────────────────
            modelBuilder.Entity<DischargeSummary>()
                .HasIndex(d => d.PatientId);

            modelBuilder.Entity<DischargeSummary>()
                .HasIndex(d => d.DoctorId);

            modelBuilder.Entity<DischargeSummary>()
                .HasOne(d => d.Patient)
                .WithMany()
                .HasForeignKey(d => d.PatientId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<DischargeSummary>()
                .HasOne(d => d.Doctor)
                .WithMany()
                .HasForeignKey(d => d.DoctorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<DischargeSummary>()
                .HasOne(d => d.Clinic)
                .WithMany()
                .HasForeignKey(d => d.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            // Tarkibiy jadvallar vipiska bilan birga o'chadi
            modelBuilder.Entity<DischargeSummaryItem>()
                .HasOne(i => i.DischargeSummary)
                .WithMany(d => d.Items)
                .HasForeignKey(i => i.DischargeSummaryId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<DischargeSummaryItem>()
                .HasIndex(i => new { i.DischargeSummaryId, i.AnalysisType, i.AnalysisId })
                .IsUnique();

            modelBuilder.Entity<DischargeSummaryComplaint>()
                .HasOne(c => c.DischargeSummary)
                .WithMany(d => d.Complaints)
                .HasForeignKey(c => c.DischargeSummaryId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<DischargeSummaryComplaint>()
                .HasOne(c => c.Complaint)
                .WithMany()
                .HasForeignKey(c => c.ComplaintId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<DischargeSummaryComplaint>()
                .HasIndex(c => new { c.DischargeSummaryId, c.ComplaintId })
                .IsUnique();

            modelBuilder.Entity<DischargeSummaryConsultation>()
                .HasOne(c => c.DischargeSummary)
                .WithMany(d => d.Consultations)
                .HasForeignKey(c => c.DischargeSummaryId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<DischargeSummaryConsultation>()
                .HasOne(c => c.Consultation)
                .WithMany()
                .HasForeignKey(c => c.ConsultationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<DischargeSummaryConsultation>()
                .HasIndex(c => new { c.DischargeSummaryId, c.ConsultationId })
                .IsUnique();

            modelBuilder.Entity<DischargeSummaryPrescription>()
                .HasOne(p => p.DischargeSummary)
                .WithMany(d => d.Prescriptions)
                .HasForeignKey(p => p.DischargeSummaryId)
                .OnDelete(DeleteBehavior.Cascade);

            // ConsultantInvitations — UNIQUE (ClinicId, DoctorId)
            modelBuilder.Entity<ConsultantInvitation>()
                .HasIndex(i => new { i.ClinicId, i.DoctorId })
                .IsUnique();

            modelBuilder.Entity<ConsultantInvitation>()
                .HasOne(i => i.Doctor)
                .WithMany()
                .HasForeignKey(i => i.DoctorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<ConsultantInvitation>()
                .HasOne(i => i.Clinic)
                .WithMany()
                .HasForeignKey(i => i.ClinicId)
                .OnDelete(DeleteBehavior.Restrict);

            // ClinicConsultants — UNIQUE (ClinicId, DoctorId)
            modelBuilder.Entity<ClinicConsultant>()
                .HasIndex(c => new { c.ClinicId, c.DoctorId })
                .IsUnique();

            modelBuilder.Entity<ClinicConsultant>()
                .HasOne(c => c.Doctor)
                .WithMany()
                .HasForeignKey(c => c.DoctorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<ClinicConsultant>()
                .HasOne(c => c.Invitation)
                .WithMany()
                .HasForeignKey(c => c.InvitationId)
                .OnDelete(DeleteBehavior.SetNull);

            // ConsultantPriceHistory
            modelBuilder.Entity<ConsultantPriceHistory>()
                .HasOne(p => p.ClinicConsultant)
                .WithMany()
                .HasForeignKey(p => p.ClinicConsultantId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ConsultantPriceHistory>()
                .HasOne(p => p.ChangedByUser)
                .WithMany()
                .HasForeignKey(p => p.ChangedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // Consultation
            modelBuilder.Entity<Consultation>()
                .HasOne(c => c.Patient)
                .WithMany()
                .HasForeignKey(c => c.PatientId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Consultation>()
                .HasOne(c => c.CreatedByAdmin)
                .WithMany()
                .HasForeignKey(c => c.CreatedByAdminId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Consultation>()
                .HasOne(c => c.Doctor)
                .WithMany()
                .HasForeignKey(c => c.DoctorId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Consultation>()
                .HasOne(c => c.ClinicConsultant)
                .WithMany()
                .HasForeignKey(c => c.ClinicConsultantId)
                .OnDelete(DeleteBehavior.Restrict);

            // ConsultationConclusions — UNIQUE (ConsultationId)
            modelBuilder.Entity<ConsultationConclusion>()
                .HasIndex(c => c.ConsultationId)
                .IsUnique();

            modelBuilder.Entity<ConsultationConclusion>()
                .HasOne(c => c.Consultation)
                .WithOne(c => c.Conclusion)
                .HasForeignKey<ConsultationConclusion>(c => c.ConsultationId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }

    // Interface for timestamped entities
    public interface ITimestamped
    {
        DateTime? CreatedAt { get; set; }
        DateTime? UpdatedAt { get; set; }
    }
}

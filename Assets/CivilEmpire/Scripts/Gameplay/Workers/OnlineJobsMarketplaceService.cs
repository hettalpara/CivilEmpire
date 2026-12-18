using System;
using System.Collections.Generic;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Multiplayer;
using CivilEmpire.Network;
using UnityEngine;

namespace CivilEmpire.Workers
{
    /// <summary>
    /// Phase 11C Real Player Hiring, Job Bidding, Counteroffers, Contract Assignment, and Authoritative Payroll Ledger Service.
    /// Coordinates NestJS REST + Socket.IO push notifications in live mode, and isolated LocalSimulation sandbox parity when offline/simulated.
    /// Integrates accepted player hires directly into WorkerManager without creating duplicate WorkerProfile entries.
    /// </summary>
    public sealed class OnlineJobsMarketplaceService : MonoBehaviour
    {
        [SerializeField] private MultiplayerManager multiplayer;
        [SerializeField] private BackendApiClient apiClient;
        [SerializeField] private OnlineAuthService authService;
        [SerializeField] private WorkerManager workerManager;
        [SerializeField] private LandManager landManager;
        [SerializeField] private PlayerEconomyManager economy;

        private readonly List<OnlineWorkerProfileDto> _onlineWorkers = new();
        private readonly List<EmployerJobPostingDto> _jobs = new();
        private readonly List<JobBidApplicationDto> _bids = new();
        private readonly List<OnlineEmploymentContractDto> _contracts = new();
        private readonly List<EmploymentWorkRecordDto> _workRecords = new();
        private readonly List<string> _notifications = new();

        private IMultiplayerProvider _boundProvider;
        private bool _simSeeded;

        public bool IsLiveBackendMode =>
            multiplayer != null && !multiplayer.IsSimulatedSession && apiClient != null && apiClient.HasAuthToken;

        public bool IsSimulatedSandbox => !IsLiveBackendMode;

        public IReadOnlyList<OnlineWorkerProfileDto> OnlineWorkers => _onlineWorkers;
        public IReadOnlyList<EmployerJobPostingDto> JobPostings => _jobs;
        public IReadOnlyList<JobBidApplicationDto> Bids => _bids;
        public IReadOnlyList<OnlineEmploymentContractDto> Contracts => _contracts;
        public IReadOnlyList<EmploymentWorkRecordDto> WorkRecords => _workRecords;
        public IReadOnlyList<string> Notifications => _notifications;
        public string LastStatusMessage { get; private set; } = string.Empty;

        public string LocalPlayerId
        {
            get
            {
                if (IsLiveBackendMode && apiClient != null && !string.IsNullOrEmpty(apiClient.PlayerId))
                    return apiClient.PlayerId;
                if (authService != null && !string.IsNullOrEmpty(authService.CurrentProfile.playerId))
                    return authService.CurrentProfile.playerId;
                if (apiClient != null && !string.IsNullOrEmpty(apiClient.PlayerId))
                    return apiClient.PlayerId;
                return "local-player";
            }
        }

        public string LocalPlayerName
        {
            get
            {
                if (authService != null && !string.IsNullOrWhiteSpace(authService.CurrentProfile.displayName))
                    return authService.CurrentProfile.displayName;
                return economy != null ? economy.CompanyName : "CivilBuilder";
            }
        }

        private void Awake()
        {
            ResolveDependencies();
        }

        private void OnEnable()
        {
            EventBus.Subscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            BindProviderEvents();
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<MultiplayerSessionChangedEvent>(OnSessionChanged);
            UnbindProviderEvents();
        }

        public void ConfigureForTests(
            MultiplayerManager mp,
            BackendApiClient api,
            OnlineAuthService auth,
            WorkerManager workers,
            LandManager land,
            PlayerEconomyManager econ)
        {
            multiplayer = mp;
            apiClient = api;
            authService = auth;
            workerManager = workers;
            landManager = land;
            economy = econ;
            _onlineWorkers.Clear();
            _jobs.Clear();
            _bids.Clear();
            _contracts.Clear();
            _workRecords.Clear();
            _notifications.Clear();
            _simSeeded = false;
            BindProviderEvents();
        }

        private void ResolveDependencies()
        {
            if (multiplayer == null) multiplayer = FindAnyObjectByType<MultiplayerManager>();
            if (apiClient == null) apiClient = FindAnyObjectByType<BackendApiClient>();
            if (authService == null) authService = FindAnyObjectByType<OnlineAuthService>();
            if (workerManager == null) workerManager = FindAnyObjectByType<WorkerManager>();
            if (landManager == null) landManager = FindAnyObjectByType<LandManager>();
            if (economy == null) economy = FindAnyObjectByType<PlayerEconomyManager>();
        }

        public void EnsureSandboxReadyIfSimulated()
        {
            ResolveDependencies();
            BindProviderEvents();
            if (IsLiveBackendMode)
            {
                // Clear simulated records when transitioning into authoritative live backend
                if (_simSeeded)
                {
                    _onlineWorkers.RemoveAll(x => x.isSimulated);
                    _jobs.RemoveAll(x => x.isSimulated);
                    _bids.RemoveAll(x => x.isSimulated);
                    _contracts.RemoveAll(x => x.isSimulated);
                    _workRecords.RemoveAll(x => x.isSimulated);
                    _simSeeded = false;
                }
                return;
            }
            if (_simSeeded) return;
            _simSeeded = true;

            _onlineWorkers.AddRange(new[]
            {
                new OnlineWorkerProfileDto
                {
                    playerId = "sim_player_alex",
                    username = "Alex Rivera [SIM]",
                    profession = "Mason",
                    skills = new[] { "Brickwork", "Foundation", "Curing" },
                    experienceYears = 5,
                    level = 4,
                    xp = 820,
                    rating = 4.8,
                    ratingCount = 9,
                    completedJobsCount = 11,
                    availabilityStatus = "Available",
                    expectedWage = 390,
                    preferredPaymentType = "Daily",
                    employmentStatus = "Available",
                    portfolioSummary = "Simulated online masonry contractor for offline sandbox testing.",
                    isSimulated = true
                },
                new OnlineWorkerProfileDto
                {
                    playerId = "sim_player_sora",
                    username = "Sora Takahashi [SIM]",
                    profession = "Electrician",
                    skills = new[] { "Conduits", "Breakers", "Solar" },
                    experienceYears = 6,
                    level = 5,
                    xp = 1140,
                    rating = 4.9,
                    ratingCount = 14,
                    completedJobsCount = 16,
                    availabilityStatus = "Available",
                    expectedWage = 460,
                    preferredPaymentType = "Daily",
                    employmentStatus = "Available",
                    portfolioSummary = "Simulated certified electrician for offline sandbox testing.",
                    isSimulated = true
                },
                new OnlineWorkerProfileDto
                {
                    playerId = "sim_player_liam",
                    username = "Liam Park [SIM]",
                    profession = "SiteSupervisor",
                    skills = new[] { "SafetyPPE", "Scheduling", "QA" },
                    experienceYears = 7,
                    level = 5,
                    xp = 1280,
                    rating = 4.7,
                    ratingCount = 8,
                    completedJobsCount = 10,
                    availabilityStatus = "Busy",
                    expectedWage = 510,
                    preferredPaymentType = "ProjectBased",
                    employmentStatus = "Contracted",
                    portfolioSummary = "Simulated supervisor currently assigned to another crew.",
                    isSimulated = true
                }
            });

            _jobs.Add(new EmployerJobPostingDto
            {
                jobId = "SIM-JOB-101",
                employerId = "sim_employer_metro",
                employerName = "Metro Civic Builders [SIM]",
                title = "Ground Floor Structural Masonry [SIM]",
                description = "Lay brick partition walls and concrete curing checks on Oakwood residential build.",
                projectId = "PROJ-SIM-01",
                plotId = "PLOT-RES-02",
                requiredProfession = "Mason",
                requiredSkillLevel = 2,
                requiredExperienceYears = 2,
                workersNeeded = 2,
                paymentType = "Daily",
                offeredWage = 410,
                estimatedDurationDays = 4,
                location = "Oakwood Residential District",
                requiredStartDateUtc = DateTime.UtcNow.ToString("O"),
                status = "Open",
                createdAt = DateTime.UtcNow.ToString("O"),
                isSimulated = true
            });
        }

        // ===== QUERIES & REFRESH =====

        public void RefreshAllFromBackend(Action<bool, string> onDone = null)
        {
            ResolveDependencies();
            EnsureSandboxReadyIfSimulated();
            if (!IsLiveBackendMode)
            {
                LastStatusMessage = "Simulated Labour Marketplace refreshed.";
                EventBus.Publish(new OnlineHiringUpdatedEvent(LastStatusMessage));
                onDone?.Invoke(true, LastStatusMessage);
                return;
            }

            RefreshWorkers(null, null, null, 0, 0, null, (_, _) =>
                RefreshJobs(null, null, null, (_, _) =>
                    RefreshMyBids((_, _) =>
                        RefreshMyContracts((ok, msg) =>
                        {
                            LastStatusMessage = ok ? "Online Hiring Marketplace synced." : msg;
                            EventBus.Publish(new OnlineHiringUpdatedEvent(LastStatusMessage));
                            onDone?.Invoke(ok, LastStatusMessage);
                        }))));
        }

        public void RefreshWorkers(
            string username,
            string profession,
            string skill,
            double minRating,
            double maxWage,
            string availability,
            Action<bool, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, "Simulated worker directory ready.");
                return;
            }

            var q = new List<string>();
            if (!string.IsNullOrWhiteSpace(username)) q.Add($"username={Uri.EscapeDataString(username.Trim())}");
            if (!string.IsNullOrWhiteSpace(profession)) q.Add($"profession={Uri.EscapeDataString(profession.Trim())}");
            if (!string.IsNullOrWhiteSpace(skill)) q.Add($"skill={Uri.EscapeDataString(skill.Trim())}");
            if (minRating > 0) q.Add($"minRating={minRating:F1}");
            if (maxWage > 0) q.Add($"maxWage={maxWage:F0}");
            if (!string.IsNullOrWhiteSpace(availability)) q.Add($"availability={Uri.EscapeDataString(availability.Trim())}");

            string path = q.Count > 0 ? "/hiring/workers?" + string.Join("&", q) : "/hiring/workers";
            apiClient.GetJson(path, (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var wrapped = JsonUtility.FromJson<OnlineWorkerListWrapper>("{\"items\":" + json + "}");
                    _onlineWorkers.Clear();
                    if (wrapped?.items != null) _onlineWorkers.AddRange(wrapped.items);
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Workers refreshed"));
                    onDone?.Invoke(true, $"Loaded {_onlineWorkers.Count} online workers.");
                    return;
                }
                onDone?.Invoke(false, "Failed to query online workers.");
            });
        }

        public List<OnlineWorkerProfileDto> FilterCachedWorkers(
            string username,
            string profession,
            double minRating,
            double maxWage,
            string availabilityOnly)
        {
            EnsureSandboxReadyIfSimulated();
            var list = new List<OnlineWorkerProfileDto>();
            string u = (username ?? string.Empty).Trim();
            string p = (profession ?? string.Empty).Trim();
            string a = (availabilityOnly ?? string.Empty).Trim();

            for (int i = 0; i < _onlineWorkers.Count; i++)
            {
                var w = _onlineWorkers[i];
                if (!string.IsNullOrEmpty(u) && !w.username.Contains(u, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(p) && !string.Equals(w.profession, p, StringComparison.OrdinalIgnoreCase)) continue;
                if (w.rating < minRating) continue;
                if (maxWage > 0 && w.expectedWage > maxWage) continue;
                if (!string.IsNullOrEmpty(a) && !string.Equals(w.availabilityStatus, a, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(w);
            }
            return list;
        }

        public void PublishMyWorkerProfile(
            WorkerProfession profession,
            string[] skills,
            int experienceYears,
            double expectedWage,
            string preferredPaymentType,
            string availabilityStatus,
            string portfolioSummary,
            Action<bool, OnlineWorkerProfileDto, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (expectedWage < 20 || expectedWage > 100000)
            {
                onDone?.Invoke(false, null, "Expected wage must be between $20 and $100,000.");
                return;
            }

            if (!IsLiveBackendMode)
            {
                var existing = _onlineWorkers.Find(w => w.playerId == LocalPlayerId);
                if (existing != null && !string.IsNullOrEmpty(existing.activeContractId) && availabilityStatus == "Available")
                {
                    onDone?.Invoke(false, null, "Cannot set availability to Available while on an active contract.");
                    return;
                }
                if (existing == null)
                {
                    existing = new OnlineWorkerProfileDto
                    {
                        playerId = LocalPlayerId,
                        username = $"{LocalPlayerName} [SIM]",
                        isSimulated = true,
                        rating = 4.5
                    };
                    _onlineWorkers.Add(existing);
                }
                existing.profession = profession.ToString();
                existing.skills = skills ?? new[] { profession.ToString() };
                existing.experienceYears = Mathf.Clamp(experienceYears, 0, 40);
                existing.expectedWage = Math.Round(expectedWage, 2);
                existing.preferredPaymentType = string.IsNullOrEmpty(preferredPaymentType) ? "Daily" : preferredPaymentType;
                existing.availabilityStatus = string.IsNullOrEmpty(availabilityStatus) ? "Available" : availabilityStatus;
                existing.portfolioSummary = portfolioSummary ?? string.Empty;
                EventBus.Publish(new OnlineHiringUpdatedEvent("Updated simulated worker profile"));
                onDone?.Invoke(true, existing, "Published simulated worker profile.");
                return;
            }

            var req = new PublishProfileReq
            {
                profession = profession.ToString(),
                skills = skills ?? new[] { profession.ToString() },
                experienceYears = Mathf.Clamp(experienceYears, 0, 40),
                availabilityStatus = availabilityStatus ?? "Available",
                expectedWage = Math.Round(expectedWage, 2),
                preferredPaymentType = preferredPaymentType ?? "Daily",
                portfolioSummary = portfolioSummary ?? string.Empty
            };
            apiClient.PostAction("/hiring/workers/profile", req, (ok, body) =>
            {
                if (ok && !string.IsNullOrEmpty(body))
                {
                    var dto = JsonUtility.FromJson<OnlineWorkerProfileDto>(body);
                    UpsertWorkerCache(dto);
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Published online worker profile"));
                    onDone?.Invoke(true, dto, "Online worker profile published.");
                    return;
                }
                onDone?.Invoke(false, null, ExtractError(body, "Failed to publish worker profile."));
            }, enqueueIfOffline: false);
        }

        // ===== EMPLOYER JOB POSTINGS =====

        public void RefreshJobs(string profession, string status, string search, Action<bool, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, "Simulated jobs refreshed.");
                return;
            }

            var q = new List<string>();
            if (!string.IsNullOrWhiteSpace(profession)) q.Add($"profession={Uri.EscapeDataString(profession.Trim())}");
            if (!string.IsNullOrWhiteSpace(status)) q.Add($"status={Uri.EscapeDataString(status.Trim())}");
            if (!string.IsNullOrWhiteSpace(search)) q.Add($"search={Uri.EscapeDataString(search.Trim())}");

            string path = q.Count > 0 ? "/hiring/jobs?" + string.Join("&", q) : "/hiring/jobs";
            apiClient.GetJson(path, (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var wrapped = JsonUtility.FromJson<EmployerJobListWrapper>("{\"items\":" + json + "}");
                    _jobs.Clear();
                    if (wrapped?.items != null) _jobs.AddRange(wrapped.items);
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Jobs refreshed"));
                    onDone?.Invoke(true, $"Loaded {_jobs.Count} jobs.");
                    return;
                }
                onDone?.Invoke(false, "Failed to load online jobs.");
            });
        }

        public void CreateJobPosting(
            string title,
            string description,
            string plotId,
            WorkerProfession requiredProfession,
            int requiredSkillLevel,
            int requiredExpYears,
            int workersNeeded,
            string paymentType,
            double offeredWage,
            int estimatedDurationDays,
            Action<bool, EmployerJobPostingDto, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (string.IsNullOrWhiteSpace(title) || title.Trim().Length < 3)
            {
                onDone?.Invoke(false, null, "Job title must be at least 3 characters.");
                return;
            }
            if (string.IsNullOrWhiteSpace(description) || description.Trim().Length < 5)
            {
                onDone?.Invoke(false, null, "Job description must be at least 5 characters.");
                return;
            }
            if (offeredWage < 20)
            {
                onDone?.Invoke(false, null, "Offered wage must be at least $20.");
                return;
            }

            if (!IsLiveBackendMode)
            {
                // Enforce project/plot ownership authorization even in LocalSimulation!
                var plot = landManager != null ? landManager.GetPlotById(plotId) : null;
                if (plot == null || !plot.IsOwnedBy(landManager.LocalPlayerId))
                {
                    onDone?.Invoke(false, null, $"Only the authorized owner of plot '{plotId}' can publish jobs.");
                    return;
                }
                var job = new EmployerJobPostingDto
                {
                    jobId = $"SIM-JOB-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                    employerId = LocalPlayerId,
                    employerName = $"{LocalPlayerName} [SIM]",
                    title = title.Trim(),
                    description = description.Trim(),
                    projectId = $"PROJ-{plotId}",
                    plotId = plotId,
                    requiredProfession = requiredProfession.ToString(),
                    requiredSkillLevel = Mathf.Clamp(requiredSkillLevel, 1, 10),
                    requiredExperienceYears = Mathf.Max(0, requiredExpYears),
                    workersNeeded = Mathf.Clamp(workersNeeded, 1, 12),
                    workersHiredCount = 0,
                    paymentType = string.IsNullOrEmpty(paymentType) ? "Daily" : paymentType,
                    offeredWage = Math.Round(offeredWage, 2),
                    estimatedDurationDays = Mathf.Clamp(estimatedDurationDays, 1, 90),
                    location = $"{plot.DistrictName} ({plotId})",
                    requiredStartDateUtc = DateTime.UtcNow.ToString("O"),
                    status = "Open",
                    createdAt = DateTime.UtcNow.ToString("O"),
                    isSimulated = true
                };
                _jobs.Insert(0, job);
                PushNotification("job_posting_updated", $"Published job '{job.title}' on {plotId} [SIM]");
                onDone?.Invoke(true, job, $"Published job '{job.title}'.");
                return;
            }

            var req = new CreateJobReq
            {
                title = title.Trim(),
                description = description.Trim(),
                projectId = $"PROJ-{plotId}",
                plotId = plotId,
                requiredProfession = requiredProfession.ToString(),
                requiredSkillLevel = Mathf.Clamp(requiredSkillLevel, 1, 10),
                requiredExperienceYears = Mathf.Max(0, requiredExpYears),
                workersNeeded = Mathf.Clamp(workersNeeded, 1, 12),
                paymentType = string.IsNullOrEmpty(paymentType) ? "Daily" : paymentType,
                offeredWage = Math.Round(offeredWage, 2),
                estimatedDurationDays = Mathf.Clamp(estimatedDurationDays, 1, 90),
                location = $"{plotId} Construction Site",
                requiredStartDateUtc = DateTime.UtcNow.ToString("O")
            };
            apiClient.PostAction("/hiring/jobs", req, (ok, body) =>
            {
                if (ok && !string.IsNullOrEmpty(body))
                {
                    var job = JsonUtility.FromJson<EmployerJobPostingDto>(body);
                    UpsertJobCache(job);
                    PushNotification("job_posting_updated", $"Published job '{job.title}' on {job.plotId}");
                    onDone?.Invoke(true, job, $"Published job '{job.title}'.");
                    return;
                }
                onDone?.Invoke(false, null, ExtractError(body, "Job creation rejected."));
            }, enqueueIfOffline: false);
        }

        public void CancelJobPosting(string jobId, Action<bool, string> onDone = null)
        {
            if (!IsLiveBackendMode)
            {
                var job = _jobs.Find(j => j.jobId == jobId);
                if (job == null || job.employerId != LocalPlayerId)
                {
                    onDone?.Invoke(false, "Only the owner can cancel this job.");
                    return;
                }
                job.status = "Cancelled";
                EventBus.Publish(new OnlineHiringUpdatedEvent("Job cancelled"));
                onDone?.Invoke(true, "Job cancelled.");
                return;
            }

            apiClient.PatchJson($"/hiring/jobs/{Uri.EscapeDataString(jobId)}", "{\"status\":\"Cancelled\"}", (ok, body) =>
            {
                if (ok && !string.IsNullOrEmpty(body))
                {
                    UpsertJobCache(JsonUtility.FromJson<EmployerJobPostingDto>(body));
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Job cancelled"));
                    onDone?.Invoke(true, "Job cancelled.");
                    return;
                }
                onDone?.Invoke(false, ExtractError(body, "Failed to cancel job."));
            });
        }

        // ===== BIDS & COUNTEROFFERS =====

        public void RefreshMyBids(Action<bool, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, "Simulated bids loaded.");
                return;
            }

            apiClient.GetJson("/hiring/bids/mine", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var wrapped = JsonUtility.FromJson<JobBidListWrapper>("{\"items\":" + json + "}");
                    _bids.Clear();
                    if (wrapped?.items != null) _bids.AddRange(wrapped.items);
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Bids synced"));
                    onDone?.Invoke(true, $"Loaded {_bids.Count} bids.");
                    return;
                }
                onDone?.Invoke(false, "Failed to load bids.");
            });
        }

        public void SubmitBid(string jobId, double proposedWage, string coverMessage, Action<bool, JobBidApplicationDto, string> onDone = null)
        {
            SubmitBidAsActor(LocalPlayerId, LocalPlayerName, jobId, proposedWage, coverMessage, onDone);
        }

        /// <summary>
        /// Supports multi-party LocalSimulation testing by allowing test harnesses to act as simulated peers,
        /// while Live Backend mode strictly enforces JWT server identity.
        /// </summary>
        public void SubmitBidAsActor(
            string actorId,
            string actorName,
            string jobId,
            double proposedWage,
            string coverMessage,
            Action<bool, JobBidApplicationDto, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (IsLiveBackendMode)
            {
                var req = new SubmitBidReq
                {
                    proposedWage = Math.Round(proposedWage, 2),
                    coverMessage = coverMessage ?? string.Empty
                };
                apiClient.PostAction($"/hiring/jobs/{Uri.EscapeDataString(jobId)}/bids", req, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var bid = JsonUtility.FromJson<JobBidApplicationDto>(body);
                        UpsertBidCache(bid);
                        EventBus.Publish(new OnlineHiringUpdatedEvent("Submitted wage bid"));
                        onDone?.Invoke(true, bid, $"Submitted bid (${bid.proposedWage:N0}).");
                        return;
                    }
                    onDone?.Invoke(false, null, ExtractError(body, "Bid submission rejected."));
                }, enqueueIfOffline: false);
                return;
            }

            var job = _jobs.Find(j => j.jobId == jobId);
            if (job == null || job.status != "Open")
            {
                onDone?.Invoke(false, null, "Job is unavailable or closed.");
                return;
            }
            if (job.employerId == actorId)
            {
                onDone?.Invoke(false, null, "Employer cannot apply to their own job posting.");
                return;
            }
            if (_contracts.Exists(c => c.workerId == actorId && c.status == "Active"))
            {
                onDone?.Invoke(false, null, "Worker already has an active employment contract.");
                return;
            }
            if (_bids.Exists(b => b.jobId == jobId && b.workerId == actorId && (b.status == "Submitted" || b.status == "CounterOffered" || b.status == "Accepted")))
            {
                onDone?.Invoke(false, null, "Duplicate application prevented: active bid already exists.");
                return;
            }
            if (proposedWage < 20)
            {
                onDone?.Invoke(false, null, "Proposed wage must be at least $20.");
                return;
            }

            var simProf = _onlineWorkers.Find(w => w.playerId == actorId);
            var newBid = new JobBidApplicationDto
            {
                bidId = $"SIM-BID-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                jobId = job.jobId,
                employerId = job.employerId,
                workerId = actorId,
                workerName = string.IsNullOrEmpty(actorName) ? actorId : actorName,
                workerProfession = simProf != null ? simProf.profession : job.requiredProfession,
                proposedWage = Math.Round(proposedWage, 2),
                counterWage = 0,
                coverMessage = coverMessage ?? string.Empty,
                status = "Submitted",
                expiresAtUtc = DateTime.UtcNow.AddHours(48).ToString("O"),
                createdAt = DateTime.UtcNow.ToString("O"),
                isSimulated = true
            };
            _bids.Insert(0, newBid);
            PushNotification("job_application_received", $"New bid from {newBid.workerName} (${newBid.proposedWage:N0}) on '{job.title}' [SIM]");
            onDone?.Invoke(true, newBid, $"Submitted bid (${newBid.proposedWage:N0}) [SIM].");
        }

        public void WithdrawBid(string bidId, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/hiring/bids/{Uri.EscapeDataString(bidId)}/withdraw", "{}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        UpsertBidCache(JsonUtility.FromJson<JobBidApplicationDto>(body));
                        EventBus.Publish(new OnlineHiringUpdatedEvent("Bid withdrawn"));
                        onDone?.Invoke(true, "Application withdrawn.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Failed to withdraw bid."));
                }, enqueueIfOffline: false);
                return;
            }

            var bid = _bids.Find(b => b.bidId == bidId);
            if (bid == null || bid.workerId != LocalPlayerId)
            {
                onDone?.Invoke(false, "Only the applicant can withdraw this bid.");
                return;
            }
            if (bid.status != "Submitted" && bid.status != "CounterOffered")
            {
                onDone?.Invoke(false, $"Cannot withdraw bid in status {bid.status}.");
                return;
            }
            bid.status = "Withdrawn";
            EventBus.Publish(new OnlineHiringUpdatedEvent("Bid withdrawn"));
            onDone?.Invoke(true, "Application withdrawn [SIM].");
        }

        public void SendCounterOffer(string bidId, double counterWage, string note, Action<bool, JobBidApplicationDto, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                var req = new CounterOfferReq { counterWage = Math.Round(counterWage, 2), employerNote = note ?? string.Empty };
                apiClient.PostAction($"/hiring/bids/{Uri.EscapeDataString(bidId)}/counteroffer", req, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var updated = JsonUtility.FromJson<JobBidApplicationDto>(body);
                        UpsertBidCache(updated);
                        EventBus.Publish(new OnlineHiringUpdatedEvent("Counteroffer sent"));
                        onDone?.Invoke(true, updated, $"Sent counteroffer ${updated.counterWage:N0}.");
                        return;
                    }
                    onDone?.Invoke(false, null, ExtractError(body, "Counteroffer rejected."));
                }, enqueueIfOffline: false);
                return;
            }

            var bid = _bids.Find(b => b.bidId == bidId);
            if (bid == null || bid.employerId != LocalPlayerId)
            {
                onDone?.Invoke(false, null, "Only the job owner can send a counteroffer.");
                return;
            }
            if (bid.status != "Submitted" && bid.status != "CounterOffered")
            {
                onDone?.Invoke(false, null, $"Cannot counteroffer in status {bid.status}.");
                return;
            }
            if (counterWage < 20)
            {
                onDone?.Invoke(false, null, "Counteroffer wage must be at least $20.");
                return;
            }
            bid.counterWage = Math.Round(counterWage, 2);
            bid.employerNote = note ?? string.Empty;
            bid.status = "CounterOffered";
            bid.expiresAtUtc = DateTime.UtcNow.AddHours(24).ToString("O");
            PushNotification("job_counteroffer_received", $"Counteroffer ${bid.counterWage:N0} sent to {bid.workerName} [SIM]");
            onDone?.Invoke(true, bid, $"Counteroffer ${bid.counterWage:N0} sent [SIM].");
        }

        public void RespondToCounterOffer(string actorId, string bidId, bool accept, Action<bool, OnlineEmploymentContractDto, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                string json = accept ? "{\"accept\":true}" : "{\"accept\":false}";
                apiClient.PostAction($"/hiring/bids/{Uri.EscapeDataString(bidId)}/respond", json, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var res = JsonUtility.FromJson<BidAcceptResponseDto>(body);
                        if (res?.bid != null) UpsertBidCache(res.bid);
                        if (res?.job != null) UpsertJobCache(res.job);
                        if (res?.contract != null) IntegrateAcceptedContract(res.contract);
                        onDone?.Invoke(true, res?.contract, accept ? "Counteroffer accepted & contract active." : "Counteroffer declined.");
                        return;
                    }
                    onDone?.Invoke(false, null, ExtractError(body, "Counteroffer response failed."));
                }, enqueueIfOffline: false);
                return;
            }

            var bid = _bids.Find(b => b.bidId == bidId);
            if (bid == null || bid.workerId != actorId)
            {
                onDone?.Invoke(false, null, "Only the applicant worker can respond to this counteroffer.");
                return;
            }
            if (bid.status != "CounterOffered")
            {
                onDone?.Invoke(false, null, $"Bid is not in CounterOffered state ({bid.status}).");
                return;
            }
            if (!accept)
            {
                bid.status = "Rejected";
                EventBus.Publish(new OnlineHiringUpdatedEvent("Counteroffer declined"));
                onDone?.Invoke(true, null, "Counteroffer declined [SIM].");
                return;
            }
            PromoteSimBidToContract(bid, out var contract, out string err);
            onDone?.Invoke(contract != null, contract, contract != null ? "Counteroffer accepted & contract active [SIM]." : err);
        }

        public void AcceptBid(string bidId, Action<bool, OnlineEmploymentContractDto, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/hiring/bids/{Uri.EscapeDataString(bidId)}/accept", "{}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var res = JsonUtility.FromJson<BidAcceptResponseDto>(body);
                        if (res?.bid != null) UpsertBidCache(res.bid);
                        if (res?.job != null) UpsertJobCache(res.job);
                        if (res?.contract != null) IntegrateAcceptedContract(res.contract);
                        onDone?.Invoke(true, res?.contract, $"Contract {res?.contract?.contractId} created.");
                        return;
                    }
                    onDone?.Invoke(false, null, ExtractError(body, "Failed to accept bid."));
                }, enqueueIfOffline: false);
                return;
            }

            var bid = _bids.Find(b => b.bidId == bidId);
            if (bid == null || bid.employerId != LocalPlayerId)
            {
                onDone?.Invoke(false, null, "Only the job employer can accept this bid.");
                return;
            }
            PromoteSimBidToContract(bid, out var contract, out string err);
            onDone?.Invoke(contract != null, contract, contract != null ? $"Contract {contract.contractId} active [SIM]." : err);
        }

        public void RejectBid(string bidId, string note = "", Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                string esc = (note ?? string.Empty).Replace("\"", string.Empty);
                apiClient.PostAction($"/hiring/bids/{Uri.EscapeDataString(bidId)}/reject", $"{{\"note\":\"{esc}\"}}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        UpsertBidCache(JsonUtility.FromJson<JobBidApplicationDto>(body));
                        EventBus.Publish(new OnlineHiringUpdatedEvent("Bid rejected"));
                        onDone?.Invoke(true, "Bid rejected.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Reject failed."));
                }, enqueueIfOffline: false);
                return;
            }

            var bid = _bids.Find(b => b.bidId == bidId);
            if (bid == null || bid.employerId != LocalPlayerId)
            {
                onDone?.Invoke(false, "Only the employer can reject this bid.");
                return;
            }
            if (bid.status == "Accepted" || bid.status == "Withdrawn")
            {
                onDone?.Invoke(false, $"Cannot reject bid in status {bid.status}.");
                return;
            }
            bid.status = "Rejected";
            bid.employerNote = note ?? string.Empty;
            PushNotification("job_bid_status_changed", $"Bid from {bid.workerName} rejected [SIM]");
            onDone?.Invoke(true, "Bid rejected [SIM].");
        }

        // ===== CONTRACTS, WORK LOGS & AUTHORITATIVE PAYROLL =====

        public void RefreshMyContracts(Action<bool, string> onDone = null)
        {
            EnsureSandboxReadyIfSimulated();
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, "Simulated contracts ready.");
                return;
            }

            apiClient.GetJson("/hiring/contracts", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var wrapped = JsonUtility.FromJson<EmploymentContractListWrapper>("{\"items\":" + json + "}");
                    _contracts.Clear();
                    if (wrapped?.items != null)
                    {
                        foreach (var c in wrapped.items) IntegrateAcceptedContract(c, emitEvent: false);
                    }
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Contracts refreshed"));
                    onDone?.Invoke(true, $"Loaded {_contracts.Count} contracts.");
                    return;
                }
                onDone?.Invoke(false, "Failed to load online contracts.");
            });
        }

        public void FetchContractWorkRecords(string contractId, Action<bool, string> onDone = null)
        {
            if (!IsLiveBackendMode)
            {
                onDone?.Invoke(true, "Simulated work records ready.");
                return;
            }
            apiClient.GetJson($"/hiring/contracts/{Uri.EscapeDataString(contractId)}", (ok, json) =>
            {
                if (ok && !string.IsNullOrEmpty(json))
                {
                    var detail = JsonUtility.FromJson<ContractDetailResponseDto>(json);
                    if (detail?.contract != null) IntegrateAcceptedContract(detail.contract, emitEvent: false);
                    if (detail?.workRecords != null)
                    {
                        _workRecords.RemoveAll(r => r.contractId == contractId);
                        _workRecords.AddRange(detail.workRecords);
                    }
                    EventBus.Publish(new OnlineHiringUpdatedEvent("Work records synced"));
                    onDone?.Invoke(true, "Contract work ledger synced.");
                    return;
                }
                onDone?.Invoke(false, "Failed to fetch contract ledger.");
            });
        }

        public void LogWorkRecord(string actorWorkerId, string contractId, double hoursWorked, string taskSummary, Action<bool, EmploymentWorkRecordDto, string> onDone = null)
        {
            if (hoursWorked <= 0 || hoursWorked > 16)
            {
                onDone?.Invoke(false, null, "Hours worked must be between 0.1 and 16.");
                return;
            }
            if (string.IsNullOrWhiteSpace(taskSummary) || taskSummary.Trim().Length < 3)
            {
                onDone?.Invoke(false, null, "Enter a task summary (min 3 characters).");
                return;
            }

            if (IsLiveBackendMode)
            {
                var req = new LogWorkReq { hoursWorked = Math.Round(hoursWorked, 2), taskSummary = taskSummary.Trim() };
                apiClient.PostAction($"/hiring/contracts/{Uri.EscapeDataString(contractId)}/work", req, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var rec = JsonUtility.FromJson<EmploymentWorkRecordDto>(body);
                        UpsertWorkRecordCache(rec);
                        EventBus.Publish(new OnlineHiringUpdatedEvent("Work log submitted"));
                        onDone?.Invoke(true, rec, $"Work log submitted (${rec.calculatedWage:N2} pending employer approval).");
                        return;
                    }
                    onDone?.Invoke(false, null, ExtractError(body, "Work submission failed."));
                }, enqueueIfOffline: false);
                return;
            }

            var contract = _contracts.Find(c => c.contractId == contractId);
            if (contract == null || contract.workerId != actorWorkerId || contract.status != "Active")
            {
                onDone?.Invoke(false, null, "Only the active contracted worker can submit work logs.");
                return;
            }
            double wage = contract.paymentType == "Hourly"
                ? Math.Round(contract.agreedWage * hoursWorked, 2)
                : Math.Round(contract.agreedWage * (hoursWorked / 8.0), 2);
            var recSim = new EmploymentWorkRecordDto
            {
                recordId = $"SIM-WREC-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                contractId = contract.contractId,
                employerId = contract.employerId,
                workerId = contract.workerId,
                workerName = contract.workerName,
                plotId = contract.plotId,
                hoursWorked = Math.Round(hoursWorked, 2),
                taskSummary = taskSummary.Trim(),
                calculatedWage = Math.Max(1.0, wage),
                approvalStatus = "PendingApproval",
                loggedAt = DateTime.UtcNow.ToString("O"),
                isSimulated = true
            };
            _workRecords.Insert(0, recSim);
            PushNotification("payroll_record_updated", $"{contract.workerName} logged {hoursWorked:F1}h (${recSim.calculatedWage:N2} pending) [SIM]");
            onDone?.Invoke(true, recSim, "Work record submitted for employer approval [SIM].");
        }

        public void ApproveWorkRecord(string recordId, bool approve, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                string json = approve ? "{\"approve\":true}" : "{\"approve\":false}";
                apiClient.PostAction($"/hiring/work-records/{Uri.EscapeDataString(recordId)}/approve", json, (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var res = JsonUtility.FromJson<WorkApproveResponseDto>(body);
                        if (res?.record != null) UpsertWorkRecordCache(res.record);
                        if (res?.contract != null) IntegrateAcceptedContract(res.contract);
                        onDone?.Invoke(true, approve ? $"Approved & paid ${res?.record?.calculatedWage:N2}." : "Work record rejected.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Approval failed."));
                }, enqueueIfOffline: false);
                return;
            }

            var rec = _workRecords.Find(r => r.recordId == recordId);
            if (rec == null || rec.employerId != LocalPlayerId)
            {
                onDone?.Invoke(false, "Only the employer can approve this work record.");
                return;
            }
            if (rec.approvalStatus != "PendingApproval")
            {
                onDone?.Invoke(false, $"Work record already {rec.approvalStatus}.");
                return;
            }
            var c = _contracts.Find(x => x.contractId == rec.contractId);
            if (!approve)
            {
                rec.approvalStatus = "Rejected";
                EventBus.Publish(new OnlineHiringUpdatedEvent("Work rejected"));
                onDone?.Invoke(true, "Work record rejected [SIM].");
                return;
            }
            if (economy != null && !economy.TryDebit(rec.calculatedWage, $"Online Payroll [{rec.contractId}]: {rec.taskSummary}", out _, rec.plotId, $"sim_pay_{rec.recordId}"))
            {
                onDone?.Invoke(false, "Insufficient funds to settle payroll.");
                return;
            }
            rec.approvalStatus = "Approved";
            rec.payrollTransactionId = $"SIM-PAY-{rec.recordId}";
            if (c != null)
            {
                c.totalHoursWorked = Math.Round(c.totalHoursWorked + rec.hoursWorked, 2);
                c.totalPaidAmount = Math.Round(c.totalPaidAmount + rec.calculatedWage, 2);
            }
            PushNotification("payroll_record_updated", $"Payroll approved: ${rec.calculatedWage:N2} for {rec.workerName} [SIM]");
            onDone?.Invoke(true, $"Approved & settled ${rec.calculatedWage:N2} [SIM].");
        }

        public void CompleteContract(string contractId, int rating1To5, Action<bool, string> onDone = null)
        {
            int cleanRating = Mathf.Clamp(rating1To5, 1, 5);
            if (IsLiveBackendMode)
            {
                apiClient.PostAction($"/hiring/contracts/{Uri.EscapeDataString(contractId)}/complete", $"{{\"rating\":{cleanRating}}}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var res = JsonUtility.FromJson<ContractCompleteResponseDto>(body);
                        if (res?.contract != null) IntegrateAcceptedContract(res.contract);
                        if (res?.workerProfile != null) UpsertWorkerCache(res.workerProfile);
                        onDone?.Invoke(true, $"Contract {contractId} completed (Rated {cleanRating}/5).");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Completion failed."));
                }, enqueueIfOffline: false);
                return;
            }

            var c = _contracts.Find(x => x.contractId == contractId);
            if (c == null || c.employerId != LocalPlayerId || c.status != "Active")
            {
                onDone?.Invoke(false, "Only the employer can complete an active contract.");
                return;
            }
            c.status = "Completed";
            c.employerRating = cleanRating;
            var w = _onlineWorkers.Find(x => x.playerId == c.workerId);
            if (w != null)
            {
                w.completedJobsCount++;
                w.availabilityStatus = "Available";
                w.employmentStatus = "Available";
                w.activeContractId = string.Empty;
            }
            workerManager?.SyncExternalContractCompletion(c.contractId, c.workerId, false);
            PushNotification("contract_updated", $"Contract '{c.jobTitle}' completed ({cleanRating}/5) [SIM]");
            onDone?.Invoke(true, $"Contract {c.contractId} completed [SIM].");
        }

        public void CancelContract(string contractId, string reason, Action<bool, string> onDone = null)
        {
            if (IsLiveBackendMode)
            {
                string esc = (reason ?? string.Empty).Replace("\"", string.Empty);
                apiClient.PostAction($"/hiring/contracts/{Uri.EscapeDataString(contractId)}/cancel", $"{{\"reason\":\"{esc}\"}}", (ok, body) =>
                {
                    if (ok && !string.IsNullOrEmpty(body))
                    {
                        var c = JsonUtility.FromJson<OnlineEmploymentContractDto>(body);
                        IntegrateAcceptedContract(c);
                        onDone?.Invoke(true, $"Contract {contractId} cancelled.");
                        return;
                    }
                    onDone?.Invoke(false, ExtractError(body, "Cancellation failed."));
                }, enqueueIfOffline: false);
                return;
            }

            var simC = _contracts.Find(x => x.contractId == contractId);
            if (simC == null || (simC.employerId != LocalPlayerId && simC.workerId != LocalPlayerId) || simC.status != "Active")
            {
                onDone?.Invoke(false, "Cannot cancel inactive or unauthorized contract.");
                return;
            }
            simC.status = "Cancelled";
            var w = _onlineWorkers.Find(x => x.playerId == simC.workerId);
            if (w != null)
            {
                w.availabilityStatus = "Available";
                w.employmentStatus = "Available";
                w.activeContractId = string.Empty;
            }
            workerManager?.SyncExternalContractCompletion(simC.contractId, simC.workerId, true);
            PushNotification("contract_updated", $"Contract '{simC.jobTitle}' cancelled [SIM]");
            onDone?.Invoke(true, $"Contract {simC.contractId} cancelled [SIM].");
        }

        // ===== INTERNAL COORDINATION & SOCKET EVENTS =====

        private void PromoteSimBidToContract(JobBidApplicationDto bid, out OnlineEmploymentContractDto contract, out string error)
        {
            contract = null;
            error = string.Empty;
            var job = _jobs.Find(j => j.jobId == bid.jobId);
            if (job == null || job.status != "Open" || job.workersHiredCount >= job.workersNeeded)
            {
                error = "Job is no longer open or already filled.";
                return;
            }
            if (_contracts.Exists(c => c.workerId == bid.workerId && c.status == "Active"))
            {
                error = "Worker already has an active contract (conflicting contracts blocked).";
                return;
            }
            if (DateTime.TryParse(bid.expiresAtUtc, out var exp) && exp.ToUniversalTime() < DateTime.UtcNow)
            {
                bid.status = "Expired";
                error = "Bid offer has expired.";
                return;
            }

            double agreed = bid.status == "CounterOffered" && bid.counterWage > 0 ? bid.counterWage : bid.proposedWage;
            contract = new OnlineEmploymentContractDto
            {
                contractId = $"SIM-ECTR-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                jobId = job.jobId,
                bidId = bid.bidId,
                employerId = job.employerId,
                employerName = job.employerName,
                workerId = bid.workerId,
                workerName = bid.workerName,
                projectId = job.projectId,
                plotId = job.plotId,
                jobTitle = job.title,
                profession = job.requiredProfession,
                paymentType = job.paymentType,
                agreedWage = agreed,
                durationDays = job.estimatedDurationDays,
                responsibilities = job.description,
                status = "Active",
                createdAt = DateTime.UtcNow.ToString("O"),
                updatedAt = DateTime.UtcNow.ToString("O"),
                isSimulated = true
            };

            bid.status = "Accepted";
            job.workersHiredCount++;
            if (job.workersHiredCount >= job.workersNeeded) job.status = "Filled";

            var w = _onlineWorkers.Find(x => x.playerId == bid.workerId);
            if (w != null)
            {
                w.availabilityStatus = "Busy";
                w.employmentStatus = "Contracted";
                w.activeContractId = contract.contractId;
            }
            IntegrateAcceptedContract(contract);
            PushNotification("contract_created", $"Contract {contract.contractId} active between {contract.employerName} & {contract.workerName} [SIM]");
        }

        private void IntegrateAcceptedContract(OnlineEmploymentContractDto contract, bool emitEvent = true)
        {
            if (contract == null || string.IsNullOrEmpty(contract.contractId)) return;
            UpsertContractCache(contract);

            if (workerManager != null)
            {
                bool isEmployerLocal = contract.employerId == LocalPlayerId;
                if (contract.status == "Active" && isEmployerLocal)
                {
                    if (!Enum.TryParse<WorkerProfession>(contract.profession, true, out var prof))
                        prof = WorkerProfession.CivilEngineer;
                    double dailyEq = contract.paymentType == "Hourly" ? contract.agreedWage * 8.0 : contract.agreedWage;
                    workerManager.UpsertOnlinePlayerContractWorker(
                        contract.workerId,
                        contract.workerName,
                        prof,
                        2,
                        dailyEq,
                        contract.plotId,
                        contract.contractId,
                        contract.durationDays,
                        out _);
                }
                else if (contract.status == "Completed" || contract.status == "Cancelled")
                {
                    workerManager.SyncExternalContractCompletion(contract.contractId, contract.workerId, contract.status == "Cancelled");
                }
            }

            if (emitEvent) EventBus.Publish(new OnlineHiringUpdatedEvent($"Contract updated: {contract.contractId}"));
        }

        private void OnSessionChanged(MultiplayerSessionChangedEvent _)
        {
            BindProviderEvents();
            EnsureSandboxReadyIfSimulated();
        }

        private void BindProviderEvents()
        {
            if (multiplayer == null) return;
            var p = multiplayer.ActiveProvider;
            if (_boundProvider == p) return;
            UnbindProviderEvents();
            _boundProvider = p;
            if (_boundProvider != null)
                _boundProvider.OnCustomSocketEvent += HandleCustomSocketEvent;
        }

        private void UnbindProviderEvents()
        {
            if (_boundProvider == null) return;
            _boundProvider.OnCustomSocketEvent -= HandleCustomSocketEvent;
            _boundProvider = null;
        }

        private void HandleCustomSocketEvent(string evt, string json)
        {
            if (string.IsNullOrEmpty(evt) || string.IsNullOrEmpty(json)) return;
            try
            {
                switch (evt)
                {
                    case "job_application_received":
                    case "job_bid_submitted":
                    {
                        var bid = JsonUtility.FromJson<JobBidApplicationDto>(json);
                        UpsertBidCache(bid);
                        PushNotification(evt, $"New bid from {bid.workerName}: ${bid.proposedWage:N0}");
                        break;
                    }
                    case "job_counteroffer_received":
                    {
                        var bid = JsonUtility.FromJson<JobBidApplicationDto>(json);
                        UpsertBidCache(bid);
                        PushNotification(evt, $"Counteroffer received: ${bid.counterWage:N0}");
                        break;
                    }
                    case "job_bid_status_changed":
                    {
                        var bid = JsonUtility.FromJson<JobBidApplicationDto>(json);
                        UpsertBidCache(bid);
                        PushNotification(evt, $"Bid {bid.bidId} status: {bid.status}");
                        break;
                    }
                    case "contract_created":
                    case "contract_updated":
                    {
                        var c = JsonUtility.FromJson<OnlineEmploymentContractDto>(json);
                        IntegrateAcceptedContract(c);
                        PushNotification(evt, $"Contract {c.contractId} ({c.status}): {c.jobTitle}");
                        break;
                    }
                    case "worker_availability_changed":
                    {
                        var w = JsonUtility.FromJson<OnlineWorkerProfileDto>(json);
                        UpsertWorkerCache(w);
                        EventBus.Publish(new OnlineHiringUpdatedEvent($"Worker {w.username}: {w.availabilityStatus}"));
                        break;
                    }
                    case "payroll_record_updated":
                    {
                        var r = JsonUtility.FromJson<EmploymentWorkRecordDto>(json);
                        UpsertWorkRecordCache(r);
                        PushNotification(evt, $"Work record {r.recordId}: {r.approvalStatus} (${r.calculatedWage:N2})");
                        break;
                    }
                    case "job_posting_updated":
                    {
                        var j = JsonUtility.FromJson<EmployerJobPostingDto>(json);
                        UpsertJobCache(j);
                        EventBus.Publish(new OnlineHiringUpdatedEvent($"Job updated: {j.title}"));
                        break;
                    }
                }
            }
            catch { /* Ignore non-matching custom socket payloads cleanly */ }
        }

        private void PushNotification(string evtType, string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            _notifications.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {msg}");
            if (_notifications.Count > 30) _notifications.RemoveAt(_notifications.Count - 1);
            LastStatusMessage = msg;
            EventBus.Publish(new OnlineHiringNotificationEvent(evtType, msg));
            EventBus.Publish(new OnlineHiringUpdatedEvent(msg));
        }

        private void UpsertWorkerCache(OnlineWorkerProfileDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.playerId)) return;
            int idx = _onlineWorkers.FindIndex(x => x.playerId == dto.playerId);
            if (idx >= 0) _onlineWorkers[idx] = dto;
            else _onlineWorkers.Insert(0, dto);
        }

        private void UpsertJobCache(EmployerJobPostingDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.jobId)) return;
            int idx = _jobs.FindIndex(x => x.jobId == dto.jobId);
            if (idx >= 0) _jobs[idx] = dto;
            else _jobs.Insert(0, dto);
        }

        private void UpsertBidCache(JobBidApplicationDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.bidId)) return;
            int idx = _bids.FindIndex(x => x.bidId == dto.bidId);
            if (idx >= 0) _bids[idx] = dto;
            else _bids.Insert(0, dto);
        }

        private void UpsertContractCache(OnlineEmploymentContractDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.contractId)) return;
            int idx = _contracts.FindIndex(x => x.contractId == dto.contractId);
            if (idx >= 0) _contracts[idx] = dto;
            else _contracts.Insert(0, dto);
        }

        private void UpsertWorkRecordCache(EmploymentWorkRecordDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.recordId)) return;
            int idx = _workRecords.FindIndex(x => x.recordId == dto.recordId);
            if (idx >= 0) _workRecords[idx] = dto;
            else _workRecords.Insert(0, dto);
        }

        private static string ExtractError(string body, string fallback)
        {
            if (string.IsNullOrWhiteSpace(body)) return fallback;
            int idx = body.IndexOf("\"message\":", StringComparison.Ordinal);
            if (idx >= 0)
            {
                int q1 = body.IndexOf('"', idx + 10);
                int q2 = q1 >= 0 ? body.IndexOf('"', q1 + 1) : -1;
                if (q1 >= 0 && q2 > q1) return body.Substring(q1 + 1, q2 - q1 - 1);
            }
            return fallback;
        }

        public void ResetModeScopedState()
        {
            _onlineWorkers.Clear();
            _jobs.Clear();
            _bids.Clear();
            _contracts.Clear();
            _workRecords.Clear();
            _simSeeded = false;
            if (IsLiveBackendMode) RefreshAllFromBackend();
            else EnsureSandboxReadyIfSimulated();
            EventBus.Publish(new OnlineHiringUpdatedEvent("Reset mode jobs cache"));
        }

        [Serializable] private sealed class PublishProfileReq { public string profession; public string[] skills; public int experienceYears; public string availabilityStatus; public double expectedWage; public string preferredPaymentType; public string portfolioSummary; }
        [Serializable] private sealed class CreateJobReq { public string title; public string description; public string projectId; public string plotId; public string requiredProfession; public int requiredSkillLevel; public int requiredExperienceYears; public int workersNeeded; public string paymentType; public double offeredWage; public int estimatedDurationDays; public string location; public string requiredStartDateUtc; }
        [Serializable] private sealed class SubmitBidReq { public double proposedWage; public string coverMessage; }
        [Serializable] private sealed class CounterOfferReq { public double counterWage; public string employerNote; }
        [Serializable] private sealed class LogWorkReq { public double hoursWorked; public string taskSummary; }
    }
}

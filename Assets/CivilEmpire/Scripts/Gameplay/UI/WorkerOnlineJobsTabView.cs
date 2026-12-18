using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CivilEmpire.Core;
using CivilEmpire.Economy;
using CivilEmpire.Land;
using CivilEmpire.Workers;
using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    /// <summary>
    /// Mobile-friendly Phase 11C Online Jobs & Bidding workspace hosted inside WorkerMarketplaceDashboard:
    /// - Find Workers (search, filter by profession/rating/wage/availability, view portfolio & completed jobs)
    /// - Available Jobs (search/filter open postings, custom wage bid dialog)
    /// - My Job Applications (bids, counteroffer negotiation accept/decline, withdraw)
    /// - My Posted Jobs (publish jobs on owned plots, accept/reject/counteroffer applicant bids, cancel job)
    /// - Active Contracts (log hours/attendance, employer-only payroll approval & settlement, complete/rate/cancel)
    /// - Employment History (completed contracts, payroll ledger records, real-time notifications)
    /// </summary>
    public sealed class WorkerOnlineJobsTabView
    {
        public enum OnlineSection
        {
            FindWorkers = 0,
            AvailableJobs = 1,
            MyApplications = 2,
            MyPostedJobs = 3,
            ActiveContracts = 4,
            EmploymentHistory = 5
        }

        private readonly OnlineJobsMarketplaceService _service;
        private readonly LandManager _land;
        private readonly PlayerEconomyManager _economy;
        private readonly Action<string> _setBanner;
        private readonly Action _rebuildRequested;

        private OnlineSection _section = OnlineSection.FindWorkers;
        private string _workerSearch = string.Empty;
        private WorkerProfession? _workerProfFilter;
        private bool _availableOnlyFilter = true;
        private double _minRatingFilter = 0.0;
        private double _maxWageFilter = 0.0;
        private string _selectedWorkerPlayerId = string.Empty;

        // Publish my own worker profile draft
        private WorkerProfession _myProfDraft = WorkerProfession.CivilEngineer;
        private string _myWageDraft = "380";
        private string _myExpDraft = "3";
        private string _mySkillsDraft = "Blueprint, Masonry, QA";
        private string _myPortfolioDraft = "Experienced online construction contractor.";
        private string _myAvailDraft = "Available";

        // Available jobs + bidding draft
        private string _jobSearch = string.Empty;
        private WorkerProfession? _jobProfFilter;
        private string _selectedJobId = string.Empty;
        private string _bidWageDraft = "400";
        private string _bidNoteDraft = "Ready to mobilize immediately.";

        // Employer job posting draft
        private string _newJobTitle = "Site Structural Mason";
        private string _newJobDesc = "Complete walling, curing checks, and site QA.";
        private string _newJobPlotId = string.Empty;
        private WorkerProfession _newJobProf = WorkerProfession.Mason;
        private string _newJobPayType = "Daily";
        private string _newJobWage = "420";
        private string _newJobDays = "4";
        private string _newJobWorkersNeeded = "1";

        // Selected posted job / bid / contract inspection
        private string _selectedPostedJobId = string.Empty;
        private string _counterWageDraft = "395";
        private string _selectedContractId = string.Empty;
        private string _workHoursDraft = "8";
        private string _workTaskDraft = "Completed masonry & QA inspection";
        private int _ratingDraft = 5;

        public OnlineSection ActiveSection => _section;

        public WorkerOnlineJobsTabView(
            OnlineJobsMarketplaceService service,
            LandManager land,
            PlayerEconomyManager economy,
            Action<string> setBanner,
            Action rebuildRequested)
        {
            _service = service;
            _land = land;
            _economy = economy;
            _setBanner = setBanner;
            _rebuildRequested = rebuildRequested;
        }

        public void OpenSection(OnlineSection sec)
        {
            _section = sec;
            _rebuildRequested?.Invoke();
        }

        public void BuildOnlineJobsUI(Transform contentRoot)
        {
            if (_service == null)
            {
                UIBuilderHelper.CreateText("NoOnlineSvc", contentRoot, "OnlineJobsMarketplaceService is not initialized.", 16, new Color(1f, 0.55f, 0.55f));
                return;
            }

            _service.EnsureSandboxReadyIfSimulated();
            EnsureDefaultOwnedPlot();

            // Mode indicator bar (Live Backend vs Simulated Sandbox)
            var modeBar = UIBuilderHelper.CreatePanel("OnlineModeStrip", contentRoot,
                _service.IsSimulatedSandbox ? new Color(0.38f, 0.25f, 0.08f, 0.96f) : new Color(0.08f, 0.30f, 0.24f, 0.96f),
                new Vector2(0.01f, 0.72f), new Vector2(0.99f, 0.79f), Vector2.zero, Vector2.zero);
            string modeLabel = _service.IsSimulatedSandbox
                ? "[SIMULATED SANDBOX] Offline / Local Simulation active — real player network calls are simulated locally."
                : $"[LIVE BACKEND] Connected as {_service.LocalPlayerName} — Authoritative Hiring, Bidding & Payroll Active";
            var modeTxt = UIBuilderHelper.CreateText("ModeTxt", modeBar, modeLabel, 13, Color.white);
            var modeRt = modeTxt.GetComponent<RectTransform>();
            modeRt.anchorMin = new Vector2(0.01f, 0f);
            modeRt.anchorMax = new Vector2(0.84f, 1f);
            modeRt.offsetMin = Vector2.zero;
            modeRt.offsetMax = Vector2.zero;

            var syncBtn = UIBuilderHelper.CreateButton("SyncOnlineJobsBtn", modeBar, "Sync Market", new Color(0.18f, 0.44f, 0.68f), () =>
            {
                _service.RefreshAllFromBackend((_, msg) =>
                {
                    _setBanner?.Invoke(msg);
                    _rebuildRequested?.Invoke();
                });
            }, 13);
            var sRt = syncBtn.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0.85f, 0.1f);
            sRt.anchorMax = new Vector2(0.99f, 0.9f);
            sRt.offsetMin = Vector2.zero;
            sRt.offsetMax = Vector2.zero;

            // 6 Section Sub-Tabs
            var secStrip = UIBuilderHelper.CreatePanel("OnlineSecTabs", contentRoot, new Color(0.12f, 0.16f, 0.22f, 1f),
                new Vector2(0.01f, 0.635f), new Vector2(0.99f, 0.715f), Vector2.zero, Vector2.zero);
            var hlg = secStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4;
            hlg.padding = new RectOffset(4, 4, 3, 3);
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            AddSecBtn(secStrip, $"Find Workers ({_service.OnlineWorkers.Count})", OnlineSection.FindWorkers);
            AddSecBtn(secStrip, $"Avail. Jobs ({_service.JobPostings.Count})", OnlineSection.AvailableJobs);
            AddSecBtn(secStrip, $"My Apps ({CountMyBids()})", OnlineSection.MyApplications);
            AddSecBtn(secStrip, $"Posted Jobs ({CountMyJobs()})", OnlineSection.MyPostedJobs);
            AddSecBtn(secStrip, $"Active Contracts ({CountActiveContracts()})", OnlineSection.ActiveContracts);
            AddSecBtn(secStrip, "History & Alerts", OnlineSection.EmploymentHistory);

            var body = UIBuilderHelper.CreatePanel("OnlineBody", contentRoot, new Color(0.08f, 0.11f, 0.16f, 0.75f),
                new Vector2(0.01f, 0.015f), new Vector2(0.99f, 0.628f), Vector2.zero, Vector2.zero);

            switch (_section)
            {
                case OnlineSection.FindWorkers: BuildFindWorkers(body); break;
                case OnlineSection.AvailableJobs: BuildAvailableJobs(body); break;
                case OnlineSection.MyApplications: BuildMyApplications(body); break;
                case OnlineSection.MyPostedJobs: BuildMyPostedJobs(body); break;
                case OnlineSection.ActiveContracts: BuildActiveContracts(body); break;
                case OnlineSection.EmploymentHistory: BuildHistoryAndAlerts(body); break;
            }
        }

        private void BuildFindWorkers(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("FindWrkLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.515f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("FindWrkRight", body, new Vector2(0.525f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "ONLINE REAL PLAYER DIRECTORY");
            var searchIn = AddInput(left, "Search by username...", _workerSearch);
            searchIn.onValueChanged.AddListener(v => _workerSearch = v);

            var fltRow = UIBuilderHelper.CreatePanel("FltRow", left, new Color(0, 0, 0, 0.01f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var rLe = fltRow.gameObject.AddComponent<LayoutElement>();
            rLe.minHeight = 34f;
            var rHlg = fltRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            rHlg.spacing = 4;
            rHlg.childForceExpandWidth = true;
            rHlg.childForceExpandHeight = true;

            UIBuilderHelper.CreateButton("ProfFlt", fltRow, _workerProfFilter.HasValue ? _workerProfFilter.Value.ToString() : "All Profs",
                new Color(0.20f, 0.36f, 0.56f), () =>
                {
                    _workerProfFilter = _workerProfFilter.HasValue
                        ? (((int)_workerProfFilter.Value + 1) >= 10 ? (WorkerProfession?)null : (WorkerProfession)((int)_workerProfFilter.Value + 1))
                        : WorkerProfession.CivilEngineer;
                    _rebuildRequested?.Invoke();
                }, 12);

            UIBuilderHelper.CreateButton("AvailFlt", fltRow, _availableOnlyFilter ? "Avail Only: ON" : "Avail Only: ALL",
                _availableOnlyFilter ? new Color(0.18f, 0.52f, 0.32f) : new Color(0.26f, 0.30f, 0.38f), () =>
                {
                    _availableOnlyFilter = !_availableOnlyFilter;
                    _rebuildRequested?.Invoke();
                }, 12);

            UIBuilderHelper.CreateButton("RatingFlt", fltRow, _minRatingFilter > 0 ? $"Rating >= {_minRatingFilter:F1}" : "Any Rating",
                new Color(0.32f, 0.30f, 0.50f), () =>
                {
                    _minRatingFilter = _minRatingFilter <= 0 ? 4.5 : (_minRatingFilter >= 4.8 ? 0.0 : 4.8);
                    _rebuildRequested?.Invoke();
                }, 12);

            UIBuilderHelper.CreateButton("ApplyWrkSearch", fltRow, "Search", new Color(0.16f, 0.52f, 0.68f), () =>
            {
                _service.RefreshWorkers(_workerSearch, _workerProfFilter?.ToString(), null, _minRatingFilter, _maxWageFilter, _availableOnlyFilter ? "Available" : null,
                    (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
            }, 12);

            var list = _service.FilterCachedWorkers(_workerSearch, _workerProfFilter?.ToString(), _minRatingFilter, _maxWageFilter, _availableOnlyFilter ? "Available" : null);
            if (list.Count == 0)
            {
                AddText("EmptyWrk", left, "No online player profiles match filters.", 14, Color.gray, 36f);
            }
            else
            {
                if (string.IsNullOrEmpty(_selectedWorkerPlayerId)) _selectedWorkerPlayerId = list[0].playerId;
                for (int i = 0; i < list.Count; i++)
                {
                    var w = list[i];
                    string badge = w.isSimulated ? "[SIM]" : "[REAL PLAYER]";
                    bool sel = w.playerId == _selectedWorkerPlayerId;
                    AddBtn($"Wrk_{w.playerId}", left,
                        $"{w.username} {badge} • {w.profession} Lv.{w.level}\n" +
                        $"Status: {w.availabilityStatus} | Rating {w.rating:F1}★ ({w.completedJobsCount} jobs) | ${w.expectedWage:N0}/{w.preferredPaymentType}",
                        sel ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.16f, 0.22f, 0.30f),
                        () => { _selectedWorkerPlayerId = w.playerId; _rebuildRequested?.Invoke(); }, 12, 46f);
                }
            }

            // Right: Selected worker profile + publish own profile
            var selected = list.Find(x => x.playerId == _selectedWorkerPlayerId) ?? (list.Count > 0 ? list[0] : null);
            if (selected != null)
            {
                AddHdr(right, $"PROFILE: {selected.username}");
                var sb = new StringBuilder();
                sb.AppendLine($"Source: {(selected.isSimulated ? "Simulated Sandbox Peer" : "Verified Online Player")}");
                sb.AppendLine($"Profession: {selected.profession} (Level {selected.level}, Exp {selected.experienceYears} yrs)");
                sb.AppendLine($"Skills: {(selected.skills != null && selected.skills.Length > 0 ? string.Join(", ", selected.skills) : "General")}");
                sb.AppendLine($"Rating: {selected.rating:F2}★ ({selected.ratingCount} reviews) | Completed Jobs: {selected.completedJobsCount}");
                sb.AppendLine($"Availability: {selected.availabilityStatus} | Employment: {selected.employmentStatus}");
                sb.AppendLine($"Expected Rate: ${selected.expectedWage:N0} ({selected.preferredPaymentType})");
                sb.AppendLine($"Portfolio: {selected.portfolioSummary}");
                AddText("SelWrkInfo", right, sb.ToString(), 13, new Color(0.88f, 0.94f, 1f), 118f);
            }

            AddHdr(right, "PUBLISH / UPDATE MY ONLINE WORKER PROFILE");
            AddBtn("CycleMyProf", right, $"My Profession: {_myProfDraft}", new Color(0.20f, 0.36f, 0.56f), () =>
            {
                _myProfDraft = (WorkerProfession)(((int)_myProfDraft + 1) % 10);
                _rebuildRequested?.Invoke();
            }, 12, 32f);
            var wIn = AddInput(right, "Expected Daily Wage...", _myWageDraft);
            wIn.onValueChanged.AddListener(v => _myWageDraft = v);
            var sIn = AddInput(right, "Skills (comma-separated)...", _mySkillsDraft);
            sIn.onValueChanged.AddListener(v => _mySkillsDraft = v);
            var pIn = AddInput(right, "Public portfolio summary...", _myPortfolioDraft);
            pIn.onValueChanged.AddListener(v => _myPortfolioDraft = v);

            AddBtn("CycleMyAvail", right, $"Availability: {_myAvailDraft}", new Color(0.26f, 0.36f, 0.46f), () =>
            {
                _myAvailDraft = _myAvailDraft == "Available" ? "Busy" : (_myAvailDraft == "Busy" ? "Offline" : "Available");
                _rebuildRequested?.Invoke();
            }, 12, 32f);

            AddBtn("PublishProfileBtn", right, "Publish My Worker Profile", new Color(0.16f, 0.56f, 0.32f), () =>
            {
                double.TryParse(_myWageDraft, NumberStyles.Any, CultureInfo.InvariantCulture, out double wage);
                int.TryParse(_myExpDraft, NumberStyles.Integer, CultureInfo.InvariantCulture, out int exp);
                string[] skills = (_mySkillsDraft ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                _service.PublishMyWorkerProfile(_myProfDraft, skills, exp, wage > 0 ? wage : 360, "Daily", _myAvailDraft, _myPortfolioDraft,
                    (_, _, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
            }, 13, 36f);
        }

        private void BuildAvailableJobs(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("AvailJobsLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.515f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("AvailJobsRight", body, new Vector2(0.525f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "OPEN ONLINE CONSTRUCTION JOBS");
            var searchIn = AddInput(left, "Search job title or plot...", _jobSearch);
            searchIn.onValueChanged.AddListener(v => _jobSearch = v);

            AddBtn("FilterJobsBtn", left,
                _jobProfFilter.HasValue ? $"Filter Profession: {_jobProfFilter.Value} (Tap to cycle)" : "Filter Profession: ALL (Tap to cycle)",
                new Color(0.20f, 0.36f, 0.56f), () =>
                {
                    _jobProfFilter = _jobProfFilter.HasValue
                        ? (((int)_jobProfFilter.Value + 1) >= 10 ? (WorkerProfession?)null : (WorkerProfession)((int)_jobProfFilter.Value + 1))
                        : WorkerProfession.Mason;
                    _rebuildRequested?.Invoke();
                }, 12, 32f);

            var openJobs = new List<EmployerJobPostingDto>();
            for (int i = 0; i < _service.JobPostings.Count; i++)
            {
                var j = _service.JobPostings[i];
                if (_jobProfFilter.HasValue && !string.Equals(j.requiredProfession, _jobProfFilter.Value.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(_jobSearch) && !j.title.Contains(_jobSearch, StringComparison.OrdinalIgnoreCase) && !j.plotId.Contains(_jobSearch, StringComparison.OrdinalIgnoreCase)) continue;
                openJobs.Add(j);
            }

            if (openJobs.Count == 0)
            {
                AddText("NoJobs", left, "No job postings found. Employers can publish jobs in 'Posted Jobs'.", 14, Color.gray, 40f);
            }
            else
            {
                if (string.IsNullOrEmpty(_selectedJobId) || !openJobs.Exists(x => x.jobId == _selectedJobId))
                    _selectedJobId = openJobs[0].jobId;

                for (int i = 0; i < openJobs.Count; i++)
                {
                    var j = openJobs[i];
                    string tag = j.isSimulated ? "[SIM]" : "[LIVE]";
                    bool sel = j.jobId == _selectedJobId;
                    AddBtn($"Job_{j.jobId}", left,
                        $"{j.title} {tag} [{j.status}]\n" +
                        $"{j.requiredProfession} | ${j.offeredWage:N0}/{j.paymentType} | {j.workersHiredCount}/{j.workersNeeded} Hired | {j.plotId}",
                        sel ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.16f, 0.22f, 0.30f),
                        () => { _selectedJobId = j.jobId; _bidWageDraft = j.offeredWage.ToString("F0", CultureInfo.InvariantCulture); _rebuildRequested?.Invoke(); }, 12, 46f);
                }
            }

            var job = openJobs.Find(x => x.jobId == _selectedJobId);
            if (job != null)
            {
                AddHdr(right, $"JOB DETAILS: {job.title}");
                AddText("JobDetailTxt", right,
                    $"Employer: {job.employerName}\nPlot / Project: {job.plotId} ({job.projectId})\nLocation: {job.location}\n" +
                    $"Required: {job.requiredProfession} (Skill Lv.{job.requiredSkillLevel}+, {job.requiredExperienceYears}y+ exp)\n" +
                    $"Pay Offer: ${job.offeredWage:N0} ({job.paymentType}) | Est. {job.estimatedDurationDays} days\n" +
                    $"Slots: {job.workersHiredCount}/{job.workersNeeded} | Status: {job.status}\nDescription: {job.description}",
                    13, new Color(0.88f, 0.94f, 1f), 122f);

                if (job.status == "Open" && job.employerId != _service.LocalPlayerId)
                {
                    AddHdr(right, "SUBMIT APPLICATION & WAGE BID");
                    var bwIn = AddInput(right, "Proposed Wage Bid ($)...", _bidWageDraft);
                    bwIn.onValueChanged.AddListener(v => _bidWageDraft = v);
                    var bnIn = AddInput(right, "Application message / availability...", _bidNoteDraft);
                    bnIn.onValueChanged.AddListener(v => _bidNoteDraft = v);

                    AddBtn("SubmitBidBtn", right, "Submit Job Application & Bid", new Color(0.16f, 0.58f, 0.32f), () =>
                    {
                        double.TryParse(_bidWageDraft, NumberStyles.Any, CultureInfo.InvariantCulture, out double wage);
                        _service.SubmitBid(job.jobId, wage > 0 ? wage : job.offeredWage, _bidNoteDraft, (_, _, msg) =>
                        {
                            _setBanner?.Invoke(msg);
                            _rebuildRequested?.Invoke();
                        });
                    }, 13, 38f);
                }
                else if (job.employerId == _service.LocalPlayerId)
                {
                    AddText("OwnJobNote", right, "You posted this job. Review bids under 'Posted Jobs'.", 13, new Color(0.96f, 0.84f, 0.42f), 32f);
                }
            }
        }

        private void BuildMyApplications(Transform body)
        {
            var col = UIBuilderHelper.CreateScrollColumn("MyAppsCol", body, new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.99f), 6);
            AddHdr(col, "MY JOB APPLICATIONS & COUNTEROFFERS");

            var mine = new List<JobBidApplicationDto>();
            for (int i = 0; i < _service.Bids.Count; i++)
            {
                if (_service.Bids[i].workerId == _service.LocalPlayerId) mine.Add(_service.Bids[i]);
            }

            if (mine.Count == 0)
            {
                AddText("NoApps", col, "No applications submitted yet. Visit 'Avail. Jobs' to bid.", 14, Color.gray, 38f);
                return;
            }

            for (int i = 0; i < mine.Count; i++)
            {
                var b = mine[i];
                var job = new List<EmployerJobPostingDto>(_service.JobPostings).Find(x => x.jobId == b.jobId);
                string title = job != null ? job.title : b.jobId;
                string counterInfo = b.status == "CounterOffered" ? $" | COUNTEROFFER: ${b.counterWage:N0} ({b.employerNote})" : "";
                AddText($"AppInfo_{b.bidId}", col,
                    $"[{b.status}] {title} — Your Bid: ${b.proposedWage:N0}{counterInfo}", 13, Color.white, 28f);

                if (b.status == "CounterOffered")
                {
                    AddBtn($"AccCounter_{b.bidId}", col, $"Accept Counteroffer (${b.counterWage:N0}) & Start Contract", new Color(0.16f, 0.58f, 0.30f), () =>
                    {
                        _service.RespondToCounterOffer(_service.LocalPlayerId, b.bidId, true, (_, _, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                    }, 12, 34f);
                    AddBtn($"DecCounter_{b.bidId}", col, "Decline Counteroffer", new Color(0.66f, 0.24f, 0.24f), () =>
                    {
                        _service.RespondToCounterOffer(_service.LocalPlayerId, b.bidId, false, (_, _, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                    }, 12, 32f);
                }
                else if (b.status == "Submitted")
                {
                    AddBtn($"Wdraw_{b.bidId}", col, "Withdraw Application", new Color(0.56f, 0.30f, 0.20f), () =>
                    {
                        _service.WithdrawBid(b.bidId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                    }, 12, 32f);
                }
            }
        }

        private void BuildMyPostedJobs(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("PostJobLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.495f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("PostJobRight", body, new Vector2(0.505f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "PUBLISH JOB FOR OWNED PROJECT / PLOT");
            var titleIn = AddInput(left, "Job Title...", _newJobTitle);
            titleIn.onValueChanged.AddListener(v => _newJobTitle = v);
            var descIn = AddInput(left, "Job Responsibilities...", _newJobDesc);
            descIn.onValueChanged.AddListener(v => _newJobDesc = v);

            AddBtn("PlotCycleBtn", left,
                string.IsNullOrEmpty(_newJobPlotId) ? "Target Plot: None Owned (Purchase Plot First)" : $"Target Owned Plot: {_newJobPlotId}",
                new Color(0.20f, 0.38f, 0.56f), () => { CycleOwnedPlot(); _rebuildRequested?.Invoke(); }, 12, 32f);

            AddBtn("JobProfCycleBtn", left, $"Required Profession: {_newJobProf}", new Color(0.22f, 0.34f, 0.52f), () =>
            {
                _newJobProf = (WorkerProfession)(((int)_newJobProf + 1) % 10);
                _rebuildRequested?.Invoke();
            }, 12, 32f);

            AddBtn("PayTypeCycleBtn", left, $"Payment Type: {_newJobPayType}", new Color(0.28f, 0.34f, 0.48f), () =>
            {
                _newJobPayType = _newJobPayType == "Daily" ? "Hourly" : (_newJobPayType == "Hourly" ? "ProjectBased" : "Daily");
                _rebuildRequested?.Invoke();
            }, 12, 32f);

            var jWageIn = AddInput(left, "Offered Wage ($)...", _newJobWage);
            jWageIn.onValueChanged.AddListener(v => _newJobWage = v);
            var jDaysIn = AddInput(left, "Est. Duration (Days)...", _newJobDays);
            jDaysIn.onValueChanged.AddListener(v => _newJobDays = v);
            var jWrkIn = AddInput(left, "Workers Needed (1-12)...", _newJobWorkersNeeded);
            jWrkIn.onValueChanged.AddListener(v => _newJobWorkersNeeded = v);

            AddBtn("PublishJobBtn", left, "Publish Employer Job Posting", new Color(0.16f, 0.58f, 0.32f), () =>
            {
                double.TryParse(_newJobWage, NumberStyles.Any, CultureInfo.InvariantCulture, out double wage);
                int.TryParse(_newJobDays, NumberStyles.Integer, CultureInfo.InvariantCulture, out int days);
                int.TryParse(_newJobWorkersNeeded, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cnt);
                _service.CreateJobPosting(_newJobTitle, _newJobDesc, _newJobPlotId, _newJobProf, 1, 1,
                    Mathf.Max(1, cnt), _newJobPayType, wage > 0 ? wage : 400, Mathf.Max(1, days),
                    (ok, created, msg) =>
                    {
                        if (ok && created != null) _selectedPostedJobId = created.jobId;
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    });
            }, 13, 38f);

            AddHdr(right, "MY POSTED JOBS & APPLICANT BIDS");
            var myJobs = new List<EmployerJobPostingDto>();
            for (int i = 0; i < _service.JobPostings.Count; i++)
            {
                if (_service.JobPostings[i].employerId == _service.LocalPlayerId) myJobs.Add(_service.JobPostings[i]);
            }
            if (myJobs.Count == 0)
            {
                AddText("NoPostJobs", right, "No jobs posted yet.", 14, Color.gray, 36f);
                return;
            }
            if (string.IsNullOrEmpty(_selectedPostedJobId) || !myJobs.Exists(x => x.jobId == _selectedPostedJobId))
                _selectedPostedJobId = myJobs[0].jobId;

            for (int i = 0; i < myJobs.Count; i++)
            {
                var j = myJobs[i];
                bool sel = j.jobId == _selectedPostedJobId;
                AddBtn($"MyJob_{j.jobId}", right,
                    $"{j.title} [{j.status}] • {j.workersHiredCount}/{j.workersNeeded} hired • ${j.offeredWage:N0}/{j.paymentType}",
                    sel ? new Color(0.18f, 0.46f, 0.68f) : new Color(0.16f, 0.22f, 0.30f),
                    () => { _selectedPostedJobId = j.jobId; _rebuildRequested?.Invoke(); }, 12, 38f);
            }

            var activeJob = myJobs.Find(x => x.jobId == _selectedPostedJobId);
            if (activeJob != null)
            {
                if (activeJob.status == "Open")
                {
                    AddBtn("CancelPostedJob", right, $"Cancel '{activeJob.title}'", new Color(0.66f, 0.22f, 0.22f), () =>
                    {
                        _service.CancelJobPosting(activeJob.jobId, (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                    }, 12, 32f);
                }

                AddHdr(right, "APPLICANT BIDS");
                var cwIn = AddInput(right, "Counteroffer Wage ($)...", _counterWageDraft);
                cwIn.onValueChanged.AddListener(v => _counterWageDraft = v);

                int countBids = 0;
                for (int i = 0; i < _service.Bids.Count; i++)
                {
                    var b = _service.Bids[i];
                    if (b.jobId != activeJob.jobId) continue;
                    countBids++;
                    AddText($"BidRow_{b.bidId}", right,
                        $"{b.workerName} ({b.workerProfession}) — Bid ${b.proposedWage:N0} | Status: {b.status}\n\"{b.coverMessage}\"",
                        12, Color.white, 36f);
                    if (b.status == "Submitted" || b.status == "CounterOffered")
                    {
                        AddBtn($"AccBid_{b.bidId}", right, $"Accept Bid & Hire {b.workerName}", new Color(0.16f, 0.58f, 0.30f), () =>
                        {
                            _service.AcceptBid(b.bidId, (_, _, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                        }, 12, 32f);
                        AddBtn($"CtrBid_{b.bidId}", right, $"Send Counteroffer (${_counterWageDraft})", new Color(0.56f, 0.42f, 0.14f), () =>
                        {
                            double.TryParse(_counterWageDraft, NumberStyles.Any, CultureInfo.InvariantCulture, out double cw);
                            _service.SendCounterOffer(b.bidId, cw > 0 ? cw : activeJob.offeredWage, "Counteroffer from employer.", (_, _, msg) =>
                            {
                                _setBanner?.Invoke(msg);
                                _rebuildRequested?.Invoke();
                            });
                        }, 12, 32f);
                        AddBtn($"RejBid_{b.bidId}", right, "Reject Bid", new Color(0.64f, 0.22f, 0.22f), () =>
                        {
                            _service.RejectBid(b.bidId, "Position filled or terms declined.", (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                        }, 12, 30f);
                    }
                }
                if (countBids == 0) AddText("NoBidsYet", right, "No bids received yet.", 13, Color.gray, 30f);
            }
        }

        private void BuildActiveContracts(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("ActCtrLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.465f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("ActCtrRight", body, new Vector2(0.475f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "ACTIVE ONLINE EMPLOYMENT CONTRACTS");
            var active = new List<OnlineEmploymentContractDto>();
            for (int i = 0; i < _service.Contracts.Count; i++)
            {
                if (_service.Contracts[i].status == "Active") active.Add(_service.Contracts[i]);
            }
            if (active.Count == 0)
            {
                AddText("NoActCtr", left, "No active online contracts.", 14, Color.gray, 38f);
                return;
            }
            if (string.IsNullOrEmpty(_selectedContractId) || !active.Exists(x => x.contractId == _selectedContractId))
                _selectedContractId = active[0].contractId;

            for (int i = 0; i < active.Count; i++)
            {
                var c = active[i];
                string role = c.employerId == _service.LocalPlayerId ? "EMPLOYER" : "WORKER";
                AddBtn($"Ctr_{c.contractId}", left,
                    $"[{role}] {c.jobTitle} ({c.plotId})\n" +
                    $"Worker: {c.workerName} | ${c.agreedWage:N0}/{c.paymentType} | Paid: ${c.totalPaidAmount:N0} ({c.totalHoursWorked:F1}h)",
                    c.contractId == _selectedContractId ? new Color(0.18f, 0.48f, 0.68f) : new Color(0.16f, 0.22f, 0.30f),
                    () =>
                    {
                        _selectedContractId = c.contractId;
                        _service.FetchContractWorkRecords(c.contractId, (_, _) => _rebuildRequested?.Invoke());
                    }, 12, 46f);
            }

            var sel = active.Find(x => x.contractId == _selectedContractId);
            if (sel == null) return;

            bool isEmployer = sel.employerId == _service.LocalPlayerId;
            bool isWorker = sel.workerId == _service.LocalPlayerId;
            AddHdr(right, $"CONTRACT: {sel.contractId} ({(isEmployer ? "Employer View" : "Worker View")})");
            AddText("CtrSummary", right,
                $"Employer: {sel.employerName}  |  Worker: {sel.workerName}\n" +
                $"Project: {sel.projectId} ({sel.plotId})  |  Profession: {sel.profession}\n" +
                $"Rate: ${sel.agreedWage:N0}/{sel.paymentType}  |  Hours Logged: {sel.totalHoursWorked:F1}h  |  Settled: ${sel.totalPaidAmount:N0}",
                13, new Color(0.88f, 0.94f, 1f), 64f);

            if (isWorker)
            {
                AddHdr(right, "LOG ATTENDANCE & WORK HOURS");
                var hrsIn = AddInput(right, "Hours Worked (e.g. 8)...", _workHoursDraft);
                hrsIn.onValueChanged.AddListener(v => _workHoursDraft = v);
                var taskIn = AddInput(right, "Work Completed Summary...", _workTaskDraft);
                taskIn.onValueChanged.AddListener(v => _workTaskDraft = v);
                AddBtn("SubmitWorkBtn", right, "Submit Attendance & Work Record", new Color(0.18f, 0.54f, 0.34f), () =>
                {
                    double.TryParse(_workHoursDraft, NumberStyles.Any, CultureInfo.InvariantCulture, out double h);
                    _service.LogWorkRecord(_service.LocalPlayerId, sel.contractId, h > 0 ? h : 4, _workTaskDraft, (_, _, msg) =>
                    {
                        _setBanner?.Invoke(msg);
                        _rebuildRequested?.Invoke();
                    });
                }, 12, 34f);
            }

            AddHdr(right, "WORK & AUTHORITATIVE PAYROLL LEDGER");
            for (int i = 0; i < _service.WorkRecords.Count; i++)
            {
                var r = _service.WorkRecords[i];
                if (r.contractId != sel.contractId) continue;
                AddText($"WRec_{r.recordId}", right,
                    $"[{r.approvalStatus}] {r.hoursWorked:F1}h — ${r.calculatedWage:N2} | {r.taskSummary}",
                    12, r.approvalStatus == "Approved" ? new Color(0.55f, 0.94f, 0.65f) : Color.white, 30f);
                if (isEmployer && r.approvalStatus == "PendingApproval")
                {
                    AddBtn($"AppPay_{r.recordId}", right, $"Approve & Settle Payroll (${r.calculatedWage:N2})", new Color(0.16f, 0.58f, 0.30f), () =>
                    {
                        _service.ApproveWorkRecord(r.recordId, true, (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                    }, 12, 32f);
                    AddBtn($"RejPay_{r.recordId}", right, "Reject Work Entry", new Color(0.62f, 0.24f, 0.24f), () =>
                    {
                        _service.ApproveWorkRecord(r.recordId, false, (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                    }, 12, 30f);
                }
            }

            if (isEmployer)
            {
                AddBtn("CycleRating", right, $"Employer Completion Rating: {_ratingDraft}/5 ★", new Color(0.32f, 0.32f, 0.50f), () =>
                {
                    _ratingDraft = (_ratingDraft % 5) + 1;
                    _rebuildRequested?.Invoke();
                }, 12, 32f);
                AddBtn("CompleteCtrBtn", right, "Complete Contract & Issue Rating", new Color(0.16f, 0.48f, 0.68f), () =>
                {
                    _service.CompleteContract(sel.contractId, _ratingDraft, (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
                }, 12, 34f);
            }

            AddBtn("CancelCtrBtn", right, "Cancel Contract", new Color(0.66f, 0.20f, 0.20f), () =>
            {
                _service.CancelContract(sel.contractId, "Mutual termination", (_, msg) => { _setBanner?.Invoke(msg); _rebuildRequested?.Invoke(); });
            }, 12, 32f);
        }

        private void BuildHistoryAndAlerts(Transform body)
        {
            var left = UIBuilderHelper.CreateScrollColumn("HistLeft", body, new Vector2(0.005f, 0.01f), new Vector2(0.545f, 0.99f), 6);
            var right = UIBuilderHelper.CreateScrollColumn("HistRight", body, new Vector2(0.555f, 0.01f), new Vector2(0.995f, 0.99f), 6);

            AddHdr(left, "COMPLETED & CANCELLED EMPLOYMENT HISTORY");
            int histCount = 0;
            for (int i = 0; i < _service.Contracts.Count; i++)
            {
                var c = _service.Contracts[i];
                if (c.status == "Active") continue;
                histCount++;
                AddText($"Hist_{c.contractId}", left,
                    $"[{c.status}] {c.jobTitle} ({c.plotId}) • Worker: {c.workerName}\n" +
                    $"Total Hours: {c.totalHoursWorked:F1}h | Total Paid: ${c.totalPaidAmount:N2} | Rating: {c.employerRating}/5",
                    12, new Color(0.86f, 0.94f, 1f), 40f);
            }
            if (histCount == 0) AddText("NoHist", left, "No completed or cancelled online contracts yet.", 14, Color.gray, 36f);

            AddHdr(right, "REAL-TIME HIRING & PAYROLL NOTIFICATIONS");
            if (_service.Notifications.Count == 0)
            {
                AddText("NoAlerts", right, "No notifications yet.", 13, Color.gray, 32f);
            }
            else
            {
                for (int i = 0; i < _service.Notifications.Count; i++)
                {
                    AddText($"Notif_{i}", right, _service.Notifications[i], 12, new Color(0.94f, 0.90f, 0.56f), 26f);
                }
            }
        }

        private void EnsureDefaultOwnedPlot()
        {
            if (_land == null) return;
            if (!string.IsNullOrEmpty(_newJobPlotId))
            {
                var existing = _land.GetPlotById(_newJobPlotId);
                if (existing != null && existing.IsOwnedBy(_land.LocalPlayerId)) return;
            }
            for (int i = 0; i < _land.Plots.Count; i++)
            {
                if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId))
                {
                    _newJobPlotId = _land.Plots[i].PlotId;
                    return;
                }
            }
            _newJobPlotId = string.Empty;
        }

        private void CycleOwnedPlot()
        {
            if (_land == null) return;
            var owned = new List<string>();
            for (int i = 0; i < _land.Plots.Count; i++)
            {
                if (_land.Plots[i].IsOwnedBy(_land.LocalPlayerId)) owned.Add(_land.Plots[i].PlotId);
            }
            if (owned.Count == 0) { _newJobPlotId = string.Empty; return; }
            int idx = owned.IndexOf(_newJobPlotId);
            _newJobPlotId = owned[(idx + 1) % owned.Count];
        }

        private int CountMyBids()
        {
            int n = 0;
            for (int i = 0; i < _service.Bids.Count; i++) if (_service.Bids[i].workerId == _service.LocalPlayerId) n++;
            return n;
        }

        private int CountMyJobs()
        {
            int n = 0;
            for (int i = 0; i < _service.JobPostings.Count; i++) if (_service.JobPostings[i].employerId == _service.LocalPlayerId) n++;
            return n;
        }

        private int CountActiveContracts()
        {
            int n = 0;
            for (int i = 0; i < _service.Contracts.Count; i++) if (_service.Contracts[i].status == "Active") n++;
            return n;
        }

        private void AddSecBtn(Transform parent, string label, OnlineSection sec)
        {
            bool active = _section == sec;
            UIBuilderHelper.CreateButton($"OSec_{sec}", parent, label,
                active ? new Color(0.16f, 0.52f, 0.72f) : new Color(0.18f, 0.24f, 0.34f),
                () => OpenSection(sec), 11);
        }

        private static InputField AddInput(Transform parent, string placeholder, string value)
        {
            var field = UIBuilderHelper.CreateInputField($"In_{Guid.NewGuid().ToString("N")[..4]}", parent, placeholder, value, 12);
            var le = field.gameObject.AddComponent<LayoutElement>();
            le.minHeight = 30f;
            le.preferredHeight = 30f;
            return field;
        }

        private static Text AddHdr(Transform parent, string title) => AddText("Hdr", parent, $"<b>{title}</b>", 13, new Color(0.98f, 0.82f, 0.28f), 26f);

        private static Text AddText(string name, Transform parent, string text, int size, Color col, float h)
        {
            var txt = UIBuilderHelper.CreateText(name, parent, text, size, col);
            var le = txt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = h;
            le.preferredHeight = h;
            return txt;
        }

        private static Button AddBtn(string name, Transform parent, string label, Color col, UnityEngine.Events.UnityAction onClick, int size, float h)
        {
            var btn = UIBuilderHelper.CreateButton(name, parent, label, col, onClick, size);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.minHeight = h;
            le.preferredHeight = h;
            return btn;
        }
    }
}

namespace CivSim.Core.Simulation
{
    /// <summary>Action parameters (M12, section 6.23): what each decision needs and does (ActionSystem). Pressures are
    /// read by the other systems (SimParams.Mind: PlotLegitimacy, PlotCoupRate, WarUrgeWeight, LawUrgeBar,
    /// PreachExposure); these set how hard a decision presses, what it costs and what it risks.</summary>
    public sealed partial class SimParams
    {
        /// <summary>Share of each pressure (plots, urges, agitation, preaching, zeal, support) that remains after a year.</summary>
        public double PressureKeep = 0.5;
        /// <summary>Actions switched off (bit 1 << ActionKind): Evaluate returns 0 for them (tests and tuning).</summary>
        public int ActionsOff;

        // ---- Political ----
        /// <summary>Plotting a coup: only below PlotLegitimacyMax (value (0.3 + 0.7 x (max - legitimacy) / max) x (0.4 + 0.6 x standing),
        /// a priest's PlotPriest of that). Each plot adds PlotGain x standing x (1 + PlotBacker x backers, at most
        /// PlotBackersMax) to Polity.CoupPlot (at most 1). The ruler finds it out with chance PlotDiscovery x
        /// legitimacy x (1 + plot): the plotter is executed (ExecutionShare) or imprisoned (PrisonYearsMin..Max), and the
        /// plot falls to PlotFoundKeep of itself.</summary>
        public double PlotLegitimacyMax = 0.6, PlotPriest = 0.3, PlotGain = 0.3, PlotBacker = 0.15, PlotDiscovery = 0.4, PlotFoundKeep = 0.3;
        public int PlotBackersMax = 4;
        /// <summary>Seeking power: in a council's capital a notable of standing >= SeekLead whose standing beats the
        /// council's leader takes the lead with chance SeekLeadChance x standing; elsewhere (or failing that) standing
        /// rises by SeekStanding x (1 - standing) with chance SeekSuccess, else falls by SeekSetback (a rebuff).</summary>
        public double SeekLead = 0.45, SeekLeadChance = 0.6, SeekStanding = 0.04, SeekSuccess = 0.7, SeekSetback = 0.05;
        /// <summary>Pressing for a law: the law the notable's town needs (famine memory above LawNeedMemory -> the state
        /// granary; raids -> conscription, repealed below ConscriptionRepeal; a merchant against tolls, a ruler of a
        /// trading polity for them) gains LawPush x (0.5 + standing) of urge (a ruler's x LawRulerWeight); an urge for
        /// another law is replaced when weaker, else weakened by as much.</summary>
        public double LawNeedMemory = 0.3, LawPush = 0.35, LawRulerWeight = 1.5;
        /// <summary>Stirring up the people: only where adults' grievance is at least RallyGrievance; value grievance /
        /// RiotThreshold x (0.3 + 0.7 x standing) (non-rebels x RallyOtherRole); adds RallyAgitation x (0.5 + standing)
        /// to the town's agitation (a season's grievance gain), at most RallyAgitationMax; the agitator's standing gains
        /// RallyStanding x (1 - standing).</summary>
        public double RallyGrievance = 0.12, RallyOtherRole = 0.4, RallyAgitation = 0.005, RallyAgitationMax = 0.012, RallyStanding = 0.01;
        /// <summary>Backing the ruler: adds BackSupport x (0.5 + standing) to Polity.Support (at most BackSupportMax, a
        /// legitimacy target term); opinions of each other rise by BackOpinion.</summary>
        public double BackSupport = 0.02, BackSupportMax = 0.06, BackOpinion = 0.1;
        /// <summary>Marriage: notables aged MarryAgeMin..MarryAgeMax, unmarried, of different houses, not kin, in the same
        /// or a linked town, the other's opinion at least MarryOpinionMin. Accepted with chance MarryAccept + opinion +
        /// MarryStatus x (standing - the other's), within 0.1..0.95.</summary>
        public int MarryAgeMin = 16, MarryAgeMax = 55;
        public double MarryOpinionMin = -0.2, MarryAccept = 0.6, MarryStatus = 0.5;
        /// <summary>Recruiting a follower: a weaker notable here without a patron and opinion of the actor >= 0, while the
        /// actor has fewer than RecruitMaxClients; accepted with chance RecruitAccept + RecruitOpinion x opinion.</summary>
        public int RecruitMaxClients = 5;
        public double RecruitAccept = 0.55, RecruitOpinion = 0.4;

        // ---- Economic ----
        /// <summary>Investing in a trade venture (a town with merchants, MerchantShare >= InvestMerchants, or a market):
        /// stakes InvestShare of personal wealth (at least InvestMin). It prospers with chance InvestOdds + InvestDrive x
        /// the merchants' drive (+ InvestMerchant for a merchant): wealth + InvestReturn x stake, and the town's goods and
        /// merchant income + InvestSpill x stake; else it fails, losing InvestLoss x stake.</summary>
        public double InvestMerchants = 0.005, InvestShare = 0.4, InvestMin = 0.5, InvestOdds = 0.45, InvestDrive = 0.3, InvestMerchant = 0.1, InvestReturn = 0.8, InvestSpill = 0.5, InvestLoss = 0.7;
        /// <summary>Leading settlers: a crowded town (population >= SettlersMinPop x FoundingMinPop, prosperity below
        /// FoundingProsperity x SettlersProsperity) with an empty linked site; FoundingShare of its people go with the
        /// leader (who moves there, standing + SettlersStanding x (1 - standing)), as in Links.Found. Rulers, high priests, generals at war and merchants stay.</summary>
        public double SettlersMinPop = 0.8, SettlersProsperity = 1.1, SettlersStanding = 0.03;
        /// <summary>Endowing the town's temple of one's own faith: FundShare of wealth (at least FundMin) goes to its
        /// stores (as food at the town's goods price); authority + FundAuthority x (0.5 + standing); standing +
        /// FundStanding x (1 - standing).</summary>
        public double FundShare = 0.5, FundMin = 0.5, FundAuthority = 0.01, FundStanding = 0.01;
        /// <summary>Hoarding: takes HoardShare x standing of the town's goods into personal wealth (at most HoardMax);
        /// the town resents it (agitation + HoardAgitation).</summary>
        public double HoardShare = 0.0005, HoardMax = 20, HoardAgitation = 0.0005;
        /// <summary>Alms: AlmsShare of wealth (at least AlmsMin) becomes food in the town's stores (at its goods price);
        /// agitation - AlmsCalm x (0.5 + standing) (down to -AlmsCalmMax); standing + AlmsStanding x (1 - standing).</summary>
        public double AlmsShare = 0.6, AlmsMin = 0.5, AlmsCalm = 0.006, AlmsCalmMax = 0.015, AlmsStanding = 0.02;

        // ---- Faith and ideas ----
        /// <summary>Preaching one's belief, at home or in the linked town where it is weakest: adds PreachGain x (0.5 +
        /// standing) to its preaching strength there (at most PreachMax; a different idea's preaching is replaced when
        /// weaker, else weakened); value 0.1 + 0.3 x (1 - the belief's share), a priest's or prophet's x PreachClergy.</summary>
        public double PreachGain = 0.4, PreachMax = 2, PreachClergy = 1.3;
        /// <summary>Founding a faith (on top of IdeaSystem's base rate): a notable who founded nothing yet, curious
        /// (curiosity z >= FoundFaithCuriosity) or visionary; value FoundFaithValue (visionaries x 2, at most 1).</summary>
        public double FoundFaithCuriosity = 1.0, FoundFaithValue = 0.25;
        /// <summary>Persecution: an orthodox (z >= PersecuteOrthodoxy) or zealous believer where a temple of their faith
        /// stands and at least PersecuteMinority of the town holds other beliefs; zeal + PersecuteZeal x (0.5 + standing),
        /// at most PersecuteZealMax.</summary>
        public double PersecuteOrthodoxy = 0.3, PersecuteMinority = 0.1, PersecuteZeal = 0.2, PersecuteZealMax = 0.6;
        /// <summary>Conversion: a notable whose belief is not the town's majority (held by at least ConvertShare) takes
        /// up the majority's; priests and founders keep their faith.</summary>
        public double ConvertShare = 0.5;

        // ---- War and violence ----
        /// <summary>Urging war on a neighbouring polity at peace: for a grudge (its strength), enmity (/ EnmityCap) or
        /// glory (UrgeGlory); adds UrgeGain x (0.5 + standing) to Polity.WarUrge (a ruler's x LawRulerWeight), at most 1.</summary>
        public double UrgeGain = 0.2, UrgeGlory = 0.4, UrgeMinCause = 0.2;
        /// <summary>Leading a raid on a linked town of another polity (or an independent one): won with chance
        /// RaidLeadOdds + RaidLeadStrength x the home's share of the pair's strength + RaidLeadStanding x standing
        /// (0.1..0.9), severity RaidLeadSevMin..1. A win takes RaidLeadLoot x severity of its goods and food home and
        /// kills RaidLeadKill x severity of its adults; its safety drops by RaidLeadSafety x severity; its polity's enmity
        /// for the raider's rises by RaidLeadEnmity. A loss kills the leader with chance RaidLeadDeath, else costs
        /// RaidLeadSetback of standing. A win adds RaidLeadGlory x (1 - standing).</summary>
        public double RaidLeadOdds = 0.25, RaidLeadStrength = 0.4, RaidLeadStanding = 0.2, RaidLeadSevMin = 0.2, RaidLeadSafety = 0.2, RaidLeadLoot = 0.15, RaidLeadKill = 0.004, RaidLeadEnmity = 0.15, RaidLeadDeath = 0.3, RaidLeadSetback = 0.1, RaidLeadGlory = 0.03, RaidLeadMinStanding = 0.15;
        /// <summary>Assassination of a hated rival (opinion <= -AssassinHate, or a grudge or revenge ambition against
        /// them, strength >= AssassinHate) here or in a linked town: succeeds with chance AssassinOdds + AssassinStanding x
        /// (standing - the target's) + AssassinBacker x backers (- AssassinGuard for a ruler; 0.05..0.8). The deed is
        /// found out with chance AssassinFound (AssassinFoundFailed after a failure): the target's kin and the target
        /// turn against the plotter (opinion - AssassinKinHate); after a failure found out, the plotter is executed with
        /// chance AssassinExecute.</summary>
        public double AssassinHate = 0.5, AssassinOdds = 0.35, AssassinStanding = 0.4, AssassinBacker = 0.05, AssassinGuard = 0.15, AssassinFound = 0.3, AssassinFoundFailed = 0.7, AssassinKinHate = 0.6, AssassinExecute = 0.5;
        /// <summary>Defection: a notable (not a ruler or priest) of a polity at war or with legitimacy below DefectLegitimacy
        /// goes over to a linked town of the enemy (or another polity); value (DefectBase + (1 - legitimacy) x 0.4 + war x
        /// 0.2) x (1.5 - mean of safety and belonging), generals and merchants x DefectRole. Caught with chance DefectCaught
        /// x legitimacy: imprisoned (PrisonYearsMin..Max).</summary>
        public double DefectLegitimacy = 0.3, DefectBase = 0.1, DefectRole = 1.3, DefectCaught = 0.3, DefectOpinion = 0.5;
    }
}

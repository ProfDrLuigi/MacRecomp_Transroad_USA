using System;
using System.Collections.Generic;
using System.Globalization;
using Cargo;
using Deck13HH.EventManagement;
using UnityEngine;

// Optional, event-driven backhaul booking. No persistent dispatcher state:
// after acceptance this is an ordinary contract on the player's schedule.
public static class ConvertedDispatcher
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("TRANSROAD_DISPATCH") == "1";
    private static MenuSchedulerJobs editor;

    public static void OnUnload(TruckData truck, JobData outbound, DynamicDatabase db,
                                StaticDatabase rules, JobFactory factory)
    {
        if (!Enabled || truck == null || outbound == null || !db || !rules || !factory) return;
        try
        {
            int owner = db.GetPlayerID();
            if (owner <= 0 || truck.PlayerID != owner || outbound.PlayerID != owner ||
                truck.ActiveScheduleNo <= 0 || truck.ActiveScheduleNo != outbound.IsInSchedule ||
                truck.ActiveJobID != outbound.ID || truck.CurrentLocation != outbound.End ||
                truck.LoadedLoads != 0 || outbound.LoadsAtStart <= 0 || !Ordinary(outbound) ||
                outbound.SingleDistanceInMiles <= 0) return;
            var schedule = db.GetSchedule(truck.ActiveScheduleNo);
            if (schedule == null || schedule.JobIDs.Count != 1 || schedule.JobIDs[0] != outbound.ID ||
                !schedule.TruckIDs.Contains(truck.ID) || (schedule.PlayerID != 0 && schedule.PlayerID != owner)) return;
            if (!editor) editor = UnityEngine.Object.FindObjectOfType<MenuSchedulerJobs>();
            if (editor && editor.EditmodeIsActive) return;

            var now = Deck13HH.Timer.CurrentDateTime;
            var player = db.GetPlayer(owner);
            string from = City(outbound.End), to = City(outbound.Start);
            if (from == null || to == null || from == to || player == null || player.IsAI ||
                !HasConcession(player, outbound.TrailerType)) return;
            var plan = new Plan();
            if (!plan.Prepare(db, rules, schedule, outbound, now)) return;
            JobData best = null;
            double bestMargin = 0;
            foreach (var offer in db.GetFreeJobs(false))
            {
                if (!Available(offer) || offer.TrailerType != outbound.TrailerType ||
                    offer.LoadsAtStart > outbound.LoadsAtStart || City(offer.Start) != from || City(offer.End) != to ||
                    offer.AssumedTrucks > schedule.TruckIDs.Count || offer.SingleDistanceInMiles <= 0 ||
                    offer.DeadlineDays <= 0 || offer.Deadline < now) continue;
                var freight = rules.GetFreightData(offer.Freight);
                if (freight == null || (freight.NeedsLicenseHazard && !plan.Hazard) ||
                    (freight.NeedsLicenseLivestock && !plan.Livestock) || (freight.NeedsLicenseTank && !plan.Tank) ||
                    db.GetClientUnlockLevel(offer.Start, owner) < Math.Max(1, freight.UnlockLevel)) continue;
                // false requests a copy with the current economic multiplier,
                // without changing the price or owner of any unselected offer.
                var quote = factory.RecalculateJobPayment(offer, false);
                double margin = plan.Margin(quote, outbound, rules.GetJobLoadingDuration(offer));
                if (margin > bestMargin || (best != null && margin == bestMargin && quote.ID < best.ID))
                {
                    bestMargin = margin;
                    best = quote;
                }
            }
            if (best == null || !Available(db.GetJob(best.ID)) || schedule.JobIDs.Count != 1) return;
            Book(best, schedule, db, factory, owner, now, from, to);
        }
        catch (Exception e)
        {
            // A failed optional lookup must never interrupt the original unload.
            Debug.LogWarning("Dispatcher: " + e);
        }
    }

    private static string City(string location)
    {
        if (string.IsNullOrEmpty(location)) return null;
        int split = location.IndexOf('_');
        return split > 0 ? location.Substring(0, split) : null;
    }

    private static bool Ordinary(JobData job)
    {
        return !job.IsCancelled && !job.IsCompleted && !job.IsLate &&
               job.IsSpecialJob == 0 && job.IsSpecialJobJob == 0;
    }

    private static bool Available(JobData job)
    {
        return job != null && job.PlayerID == 0 && job.IsInSchedule == 0 && Ordinary(job) &&
               !job.StartClientLocked && !job.IsRecurringJob && job.LoadsAtStart > 0 &&
               job.LoadsAtStart == job.TotalLoadsToTransport && job.LoadsAtEnd == 0;
    }

    private static bool HasConcession(PlayerData player, string trailer)
    {
        switch (trailer)
        {
            case "DryVan": return player.HasDryVanConcession;
            case "Reefer": return player.HasReeferConcession;
            case "Flatbed": return player.HasFlatbedConcession;
            case "Tank": return player.HasTankConcession;
            case "Livestock": return player.HasLivestockConcession;
            case "Car": return player.HasCarConcession;
            case "Dump": return player.HasDumpConcession;
            default: return false;
        }
    }

    private struct Plan
    {
        public bool Hazard, Livestock, Tank;
        private int trucks;
        private double speed, milesCost, hourlyCost, timeLeft, outwardHours;

        public bool Prepare(DynamicDatabase db, StaticDatabase rules, ScheduleData schedule,
                            JobData job, DateTime now)
        {
            trucks = schedule.TruckIDs.Count;
            speed = rules.GetBalancingValueTruckSpeed();
            timeLeft = ((job.IsRecurringJob ? job.DeadlineRecurringJobWeek : job.Deadline) - now).TotalHours;
            if (trucks <= 0 || speed <= 0 || timeLeft <= 0) return false;
            outwardHours = job.SingleDistanceInMiles / speed + 2 * rules.GetJobLoadingDuration(job);
            Hazard = Livestock = Tank = true;
            double fuel = db.GetFuelPriceFluctuation().Price;
            if (fuel <= 0) return false;
            foreach (int id in schedule.TruckIDs)
            {
                var t = db.GetTruck(id);
                if (t == null || t.PlayerID != job.PlayerID || t.JobToJobSwitch_NextScheduleNo != 0 ||
                    t.JobToJobSwitch_NextJobID != 0 || t.HasBreakDown || t.MaintenanceRunning ||
                    t.StartMaintenanceAtDestination || t.IsInTakeover || t.DriverID <= 0 || t.FuelEconomy <= 0 ||
                    t.ConnectedWithTrailerID <= 0 || t.TrailerType != job.TrailerType || t.MaxLoads != 1) return false;
                var d = db.GetDriver(t.DriverID);
                var trailer = db.GetTrailer(t.ConnectedWithTrailerID);
                if (d == null || trailer == null || trailer.Type != job.TrailerType || trailer.ConnectedWithTruckID != id ||
                    d.TruckID != id || d.HasQuit || d.IsInTraining ||
                    (trailer.Type == "Flatbed" && !d.HasFlatbedLicense) ||
                    (trailer.Type == "Dump" && !d.HasDumpLicense) ||
                    (trailer.Type == "Car" && !d.HasCarLicense)) return false;
                Hazard &= d.HasHazardLicense;
                Livestock &= d.HasLivestockLicense;
                Tank &= d.HasTankLicense;
                milesCost = Math.Max(milesCost, fuel / t.FuelEconomy + d.SalaryPerMile);
                hourlyCost = Math.Max(hourlyCost, (d.SalaryPerWeek + t.RunningCost + trailer.RunningCost) / 168.0);
            }
            return true;
        }

        public double Margin(JobData back, JobData outbound, int loadingHours)
        {
            // One transport per trip. Allow local transfers between clients and
            // ten percent time reserve on both contracts. Ignore completion bonuses.
            int transfers = (outbound.End == back.Start ? 0 : 1) + (back.End == outbound.Start ? 0 : 1);
            double distance = back.SingleDistanceInMiles + transfers * speed;
            double backHours = distance / speed + 2 * loadingHours;
            double returns = Math.Ceiling((double)back.LoadsAtStart / trucks);
            double outward = Math.Ceiling((double)outbound.LoadsAtStart / trucks);
            double toLastReturn = returns * backHours + (returns - 1) * outwardHours;
            double toLastDelivery = toLastReturn + outwardHours +
                (outward - returns) * (outwardHours + outbound.SingleDistanceInMiles / speed);
            if (toLastDelivery * 1.1 > timeLeft || toLastReturn * 1.1 > back.DeadlineDays * 24.0) return 0;
            return (back.PaymentPerTrip - distance * milesCost - backHours * hourlyCost) * back.LoadsAtStart;
        }
    }

    private static void Book(JobData job, ScheduleData schedule, DynamicDatabase db, JobFactory factory,
                             int owner, DateTime now, string from, string to)
    {
        var before = db.CopyJob(job.ID);
        job.PlayerID = owner;
        job.IsInSchedule = schedule.ScheduleNo;
        job.Deadline = now.AddDays(job.DeadlineDays);
        job.ForcedCancellationHours = now.Hour;
        try
        {
            db.UpdateJob(job);
            db.AddJobToSchedule(schedule.ScheduleNo, job.ID);
        }
        finally
        {
            // Schedule callbacks run synchronously, after the ID is appended.
            // Roll back ownership only if the schedule never acquired the job.
            if (!schedule.JobIDs.Contains(job.ID)) db.UpdateJob(before);
        }
        if (!schedule.JobIDs.Contains(job.ID)) return;
        Debug.Log("Dispatcher: booked " + job.ID + " schedule " + schedule.ScheduleNo + " " + from + " -> " + to);
        EventManager.SendEvent(factory, GameEventType.CREATE_JOBS, new object[] { new List<string> { job.Start } });
        bool de = CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "de";
        var news = new NewstickerItemData {
            NewsType = NewstickerManager.NewsType.JOB_DELIVERED,
            NewsIcon = "schedule_green", NewsIconText = schedule.ScheduleNo.ToString(),
            IntData = schedule.ScheduleNo, TimeStamp = now,
            NewsText = (de ? "Disponent · Rückfracht " : "Dispatcher · Return load ") +
                       LocaLabels.GetCityLoca(from) + " → " + LocaLabels.GetCityLoca(to) + " (" + job.LoadsAtStart + "×)"
        };
        EventManager.SendEvent(factory, UiEventType.CREATE_NEWSTICKER_ITEM, new object[] { news });
    }
}

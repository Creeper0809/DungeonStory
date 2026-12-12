using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // All parts share the facility view's mesh batch. Poses only change part positions and sizes.
    internal sealed class GridInteractionArt
    {
        private static readonly Color32 Ink = new Color32(40, 47, 56, 255);
        private static readonly Color32 Wood = new Color32(147, 89, 65, 255);
        private static readonly Color32 Oak = new Color32(213, 157, 98, 255);
        private static readonly Color32 Cream = new Color32(249, 235, 198, 255);
        private static readonly Color32 Brass = new Color32(244, 185, 74, 255);
        private static readonly Color32 Teal = new Color32(53, 132, 137, 255);
        private static readonly Color32 Mint = new Color32(149, 222, 196, 255);
        private static readonly Color32 Coral = new Color32(216, 105, 81, 255);
        private static readonly Color32 Plum = new Color32(134, 101, 169, 255);
        private static readonly Color32 Skin = new Color32(242, 185, 143, 255);
        private static readonly Color32 Hair = new Color32(84, 58, 55, 255);
        private static readonly Color32 Metal = new Color32(151, 176, 181, 255);
        private static readonly Color32 Stream = new Color32(93, 219, 241, 255);
        private readonly GridFacilityView view;

        internal GridInteractionArt(GridFacilityView view) => this.view = view;

        internal readonly struct Fixture
        {
            internal readonly string Id;
            internal readonly bool Valid;
            internal readonly bool Authored;
            internal readonly FacilityInteractionKind Kind;
            internal readonly Vector2 Center, Right, Up;
            internal readonly float FloorY;
            internal readonly float? OccupantClipBelow;
            internal readonly float? OccupantClipRight;
            internal readonly Vector2? OccupantCoveredUpperRight;
            internal readonly int Places;

            internal Fixture(in FacilitySnapshot facility) : this(facility, facility.Definition.Interaction) { }

            internal Fixture(in FacilitySnapshot facility, FacilityInteraction interaction)
            {
                Id = facility.Id;
                Kind = interaction.Kind;
                Places = facility.Definition.Seats;
                Valid = true;
                Authored = false;
                OccupantClipBelow = null;
                OccupantClipRight = null;
                OccupantCoveredUpperRight = null;
                var point = facility.Definition.Network.WorldPoint(facility.Cell, facility.Rotation, interaction.Anchor.x, interaction.Anchor.y);
                Center = new Vector2((float)point.x + .5f, (float)point.y + .5f);
                FloorY = facility.Cell.Y;
                float angle = (interaction.AngleDegrees + 90 * facility.Rotation) * Mathf.Deg2Rad;
                Right = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Up = new Vector2(-Right.y, Right.x);
            }

            internal Vector2 Point(float x, float y) => Center + Right * x + Up * y;
            internal Fixture(in Fixture source, Vector2 center, float angleDegrees, float? clipBelow, float? clipRight, Vector2? coveredUpperRight)
            {
                Id=source.Id; Valid=source.Valid; Authored=true; Kind=source.Kind; Places=source.Places; FloorY=source.FloorY;
                Center=center;float radians=angleDegrees*Mathf.Deg2Rad;
                OccupantClipBelow=clipBelow;
                OccupantClipRight=clipRight;
                OccupantCoveredUpperRight=coveredUpperRight;
                Right=new Vector2(Mathf.Cos(radians),Mathf.Sin(radians));Up=new Vector2(-Right.y,Right.x);
            }
            internal float SleepingOffset(int slot) =>
                (slot - (Places - 1) * .5f) * Mathf.Min(.36f, .72f / Mathf.Max(1, Places));

            internal Fixture(in Fixture bed, int slot)
            {
                Id = bed.Id; Valid = bed.Valid; Kind = bed.Kind; Places = bed.Places;
                Authored = bed.Authored;
                OccupantClipBelow = bed.OccupantClipBelow;
                OccupantClipRight = bed.OccupantClipRight;
                OccupantCoveredUpperRight = bed.OccupantCoveredUpperRight;
                FloorY = bed.FloorY;
                Right = bed.Right; Up = bed.Up;
                Center = bed.Point(0, bed.SleepingOffset(slot));
            }
            internal Fixture(in Fixture fixture, float verticalShift)
            {
                Id = fixture.Id; Valid = fixture.Valid; Kind = fixture.Kind; Places = fixture.Places;
                Authored = fixture.Authored;
                OccupantClipBelow = fixture.OccupantClipBelow is float clip ? clip + verticalShift : null;
                OccupantClipRight = fixture.OccupantClipRight;
                OccupantCoveredUpperRight = fixture.OccupantCoveredUpperRight is Vector2 cover ? cover+Vector2.up*verticalShift : null;
                Right = fixture.Right; Up = fixture.Up; FloorY = fixture.FloorY;
                Center = fixture.Center + Vector2.up * verticalShift;
            }
        }

        internal readonly struct MemberLook
        {
            internal readonly Color32 Color;
            internal readonly IReadOnlyList<KinShape> Parts;
            private MemberLook(Color32 color, IReadOnlyList<KinShape> parts = null)
            { Color = color; Parts = parts; }

            internal static MemberLook Patron(string characterId)
            {
                int palette = characterId[characterId.Length - 1] % 3;
                return new MemberLook(palette == 0 ? Plum : palette == 1 ? Coral : Teal);
            }

            internal static MemberLook? ForWorker(GridWorld world, string id)
            {
                if (world.TryReadKinAppearance(id, out var kin))
                    return new MemberLook(default, kin.Parts);
                return world.TryReadKinOrigin(id, out _, out _) ? Patron(id) : (MemberLook?)null;
            }
        }

        internal readonly struct WorkerPose
        {
            internal readonly Fixture Fixture;
            internal readonly Vector2 Position;
            internal readonly float Blend, Progress, Motion;
            private WorkerPose(Fixture fixture, Vector2 position, float blend, float progress, float motion)
            { Fixture = fixture; Position = position; Blend = blend; Progress = progress; Motion = motion; }

            internal static WorkerPose Visitor(Fixture fixture, Vector2 standing, in ResidentSnapshot resident, float walkingOffset = 0)
            {
                float elapsed = (float)resident.FacilityUseSeconds;
                float progress = (float)resident.FacilityUseProgress;
                float blend = resident.UsingFacility ? Ease(elapsed / .55f) * Ease((1 - progress) / .15f) : 0;
                bool isTap = fixture.Kind == FacilityInteractionKind.Tap;
                var station = isTap ? fixture.Point(-.47f, -.22f) : fixture.Point(.035f, .015f);
                if (isTap) station.y = fixture.FloorY + GridActorSymbols.StandingHeight + walkingOffset;
                if (isTap)
                {
                    float approach = Ease((1.25f - Vector2.Distance(standing, station)) / .80f);
                    blend = resident.UsingFacility
                        ? Mathf.Lerp(approach, 1, Ease(elapsed / .38f)) * Ease((1 - progress) / .12f)
                        : approach;
                }
                return new WorkerPose(fixture, Vector2.Lerp(standing, station, blend), blend, progress, Mathf.Sin(elapsed * 7));
            }

            internal static WorkerPose Bed(Fixture fixture, Vector2 position, float blend, in ResidentSnapshot resident)
            {
                float progress = (float)resident.FacilityUseProgress;
                return new WorkerPose(fixture, position, blend, progress, Mathf.Sin((float)resident.FacilityUseSeconds * 7));
            }

            internal static WorkerPose Patient(Vector2 position, Fixture bed, bool carried)
            {
                var center = bed.Valid ? bed.Point(.035f, .015f) :
                    position + Vector2.up * (carried ? .25f : -.19f);
                return new WorkerPose(bed, center, 1, 0, 0);
            }

            internal static WorkerPose Cashier(Fixture fixture, bool scanning, double seconds, float walkingOffset = 0)
            {
                float motion = scanning ? Mathf.PingPong((float)(seconds % 1) * 2, 1) : 0;
                var position = fixture.Point(.15f, .17f);
                position.y = fixture.FloorY + GridActorSymbols.StandingHeight + walkingOffset;
                return new WorkerPose(fixture, position, scanning ? 1 : 0, 0, motion);
            }
        }

        private static float Ease(float value) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(value));
        private void Rect(Vector2 center, float width, float height, Color32 color, float depth, bool carried=false)
        {
            if(carried)view.CarriedBox(center, Vector2.right * (width * .5f), Vector2.up * (height * .5f), color, depth);
            else view.Box(center, Vector2.right * (width * .5f), Vector2.up * (height * .5f), color, depth);
        }
        private void Rect(in Fixture f, float x, float y, float width, float height, Color32 color, float depth) =>
            view.Box(f.Point(x, y), f.Right * (width * .5f), f.Up * (height * .5f), color, depth);

        internal void DrawFixture(in Fixture f)
        {
            switch (f.Kind)
            {
                case FacilityInteractionKind.Bed:
                    int places = Mathf.Max(1, f.Places);
                    float spread = places > 1 ? 2 * f.SleepingOffset(places - 1) : 0;
                    Rect(f, 0, -.12f, .94f, .24f + spread, Wood, .091f);
                    Rect(f, -.39f, -.24f - spread / 2, .085f, .12f, Oak, .092f);
                    Rect(f, .39f, -.24f - spread / 2, .085f, .12f, Oak, .092f);
                    Rect(f, 0, .02f, .92f, .32f + spread, Cream, .093f);
                    Rect(f, -.13f, -.005f, .65f, .34f + spread, Teal, .094f);
                    Rect(f, .15f, -.005f, .08f, .34f + spread, Mint, .095f);
                    Rect(f, -.37f, -.005f, .025f, .34f + spread, Mint, .095f);
                    for (int slot = 0; slot < places; slot++)
                    {
                        float offset = places > 1 ? f.SleepingOffset(slot) : 0;
                        Rect(f, .31f, .04f + offset, .22f, .22f, Metal, .095f);
                        Rect(f, .31f, .06f + offset, .21f, .20f, Cream, .096f);
                    }
                    Rect(f, .445f, .05f, .06f, .44f + spread, Oak, .097f);
                    break;
                case FacilityInteractionKind.Tap:
                    Rect(f, -.10f, -.32f, .59f, .14f, Metal, .091f);
                    Rect(f, -.10f, -.28f, .68f, .12f, Cream, .092f);
                    Rect(f, -.10f, -.245f, .53f, .065f, Teal, .093f);
                    Rect(f, -.23f, -.08f, .085f, .32f, Metal, .094f);
                    Rect(f, -.23f, .02f, .11f, .11f, Brass, .095f);
                    Rect(f, -.105f, .075f, .29f, .07f, Metal, .096f);
                    Rect(f, 0, .035f, .075f, .12f, Cream, .097f);
                    break;
                case FacilityInteractionKind.Shelf:
                    Rect(f, 0, -.04f, .87f, .63f, Wood, .091f);
                    Rect(f, 0, -.035f, .76f, .53f, Ink, .092f);
                    for (int row = 0; row < 2; row++)
                    {
                        float y = -.28f + row * .25f;
                        Rect(f, 0, y, .89f, .055f, Oak, .094f);
                        Rect(f, .21f, y, .085f, .03f, Cream, .095f);
                    }
                    Rect(f, 0, .29f, .94f, .075f, Oak, .094f);
                    break;
                case FacilityInteractionKind.Checkout:
                    Rect(f, 0, -.15f, .88f, .33f, Wood, .090f);
                    Rect(f, 0, -.13f, .78f, .22f, Teal, .091f);
                    Rect(f, 0, .005f, .92f, .075f, Oak, .092f);
                    Rect(f, -.20f, .065f, .29f, .10f, Metal, .093f);
                    Rect(f, -.21f, .16f, .21f, .14f, Ink, .094f);
                    Rect(f, -.21f, .17f, .15f, .065f, Mint, .095f);
                    Rect(f, .19f, .055f, .18f, .045f, Ink, .094f);
                    break;
            }
        }

        private static Vector2 StockPosition(in Fixture f, int slot) => f.Point(-.25f + (slot % 3) * .25f, -.185f + (slot / 3) * .25f);

        internal void DrawFixtureContents(in Fixture f, int stock, int flow)
        {
            if (f.Kind == FacilityInteractionKind.Shelf)
            {
                for (int i = 0; i < stock; i++) Package(StockPosition(f, i), .105f);
            }
            if (f.Kind != FacilityInteractionKind.Tap) return;
            Rect(f, -.23f, .145f, .055f, .12f, Metal, .105f);
            Rect(f, flow > 0 ? -.16f : -.27f, .195f, flow > 0 ? .19f : .12f, .046f, Coral, .106f);
            if (flow == 0) return;
            Rect(f, 0, -.133f, .055f, .23f, Stream, .108f);
            Rect(f, -.012f, -.06f - .024f * (flow % 5), .014f, .068f, Cream, .109f);
            Rect(f, -.045f, -.218f + .012f * (flow % 3), .038f, .022f, Stream, .109f);
            Rect(f, .049f, -.218f + .012f * ((flow + 1) % 3), .032f, .021f, Stream, .109f);
        }

        private void Package(Vector2 p, float depth) => view.DrawProp(WorldPropKind.Package,p,depth);

        internal void DrawWorker(in WorkerPose pose, in ConstructionWorkerSnapshot worker, MemberLook? form)
        {
            var f = pose.Fixture;
            var c = pose.Position;
            if (!f.Valid)
            {
                var resting = new Body(view, c, 1, default, 1);
                resting.Draw(Coral, 0, true);
                if (form.HasValue) resting.DrawAdornments(form.Value);
                return;
            }
            if (f.Kind == FacilityInteractionKind.Bed)
            {
                float breath = pose.Blend * pose.Motion * .007f;
                var body = new Body(view, c + f.Up * breath, 1, f, pose.Blend);
                body.Draw(Teal, worker.NextCell.HasValue ? worker.TravelFraction : 0, pose.Blend > .7f);
                if (form.HasValue) body.DrawAdornments(form.Value);
                if (pose.Blend > .68f && !f.Authored)
                {
                    float cover = Ease((pose.Blend - .68f) / .32f);
                    Rect(f, -.10f, -.013f, .61f * cover, .267f + breath, Teal, .155f);
                    Rect(f, -.10f + .265f * cover, -.013f, .07f * cover, .267f + breath, Mint, .156f);
                    Rect(f, -.10f - .205f * cover, -.013f, .021f * cover, .267f + breath, Mint, .156f);
                }
                return;
            }
            if (f.Kind == FacilityInteractionKind.Tap)
            {
                var body = new Body(view, c, f.Center.x >= c.x ? 1 : -1);
                body.Draw(Teal, worker.NextCell.HasValue ? worker.TravelFraction : 0, false);
                if (form.HasValue) body.DrawAdornments(form.Value);
                var rest = body.Point(.13f, -.035f);
                float washing = Ease((pose.Progress - .10f) / .16f) * Ease((.94f - pose.Progress) / .13f);
                var hand = Vector2.Lerp(f.Point(-.20f, .19f), f.Point(-.025f, -.12f + pose.Motion * .022f), washing);
                Arm(body.Point(.08f, .07f), Vector2.Lerp(rest, hand, pose.Blend), Teal);
                return;
            }
            var clerk = new Body(view, c, -1);
            clerk.Draw(Teal, 0, false);
            if (form.HasValue) clerk.DrawAdornments(form.Value);
            clerk.Part(0, -.02f, .15f, .14f, Cream, .147f);
            Arm(clerk.Point(.08f, .06f), Vector2.Lerp(f.Point(.11f, .065f), f.Point(-.14f, .08f), pose.Motion), Cream);
            if (pose.Blend > 0)
                Rect(f, .18f, .067f, .14f * (.5f + .5f * pose.Motion), .025f, Mint, .151f);
        }

        internal Vector2 DrawCook(Vector2 position, in ConstructionWorkerSnapshot worker, bool carryingMeal, MemberLook? form)
        {
            Vector2 surface=default;
            bool cooking=!carryingMeal&&!worker.NextCell.HasValue&&view.TryReadCookingSurface(worker.Id,out surface);
            // Keep the arrived worker at the navigation anchor. The utensil belongs to
            // the work surface; changing duties must not pull the body toward the pot.
            var chef = new Body(view, position, cooking || worker.NextCell is { } next && next.X < worker.Cell.X ? -1 : 1);
            chef.Draw(Cream, worker.NextCell.HasValue ? worker.TravelFraction : 0, false);
            if (form.HasValue) chef.DrawAdornments(form.Value);
            if (carryingMeal) Dish(view.TryReadDisplayedHand(out var hand) ? hand : chef.Point(.145f, .04f),true);
            if(cooking)
            {
                float beat=Mathf.Floor((float)view.ArtSeconds*5)%4;
                // The authored surface is the bowl/pot rim. Keep the tool above it.
                var spoon=surface+new Vector2((beat-1.5f)/32,.125f);
                view.DrawProp(WorldPropKind.Ladle,spoon,.155f);
                view.CookingSteam(worker.Id,surface);
            }
            return position;
        }

        internal static Vector2 DiningSeat(Vector2 position, Vector2 table) =>
            table + Vector2.ClampMagnitude(position - table, .34f);

        internal Vector2 DrawResidentDiner(Vector2 position, Vector2 table, ShopPhase phase, float progress, MemberLook? form)
        {
            var seat = view.TryReadDiningSeat(out var assignedSeat) ? assignedSeat : DiningSeat(position, table);
            var body = new Body(view, seat, table.x >= seat.x ? 1 : -1, insideFurniture: true);
            DrawDiningPose(body, Mint, 0, true, phase, progress);
            if (form.HasValue) body.DrawAdornments(form.Value);
            return seat;
        }

        internal void DrawDiningCustom(Vector2 position, int facing, double elapsed, MemberLook? form)
        {
            float bow = .5f - .5f * Mathf.Cos((float)elapsed * Mathf.PI * 1.4f);
            var body = new Body(view, position, facing, lean: .16f * bow, height: 1 - .09f * bow);
            body.Draw(Mint, 0, false);
            if (form.HasValue) body.DrawAdornments(form.Value);
            Arm(body.Point(.07f, .06f), body.Point(.08f + .035f * bow, .13f + .055f * bow), Mint);
            Arm(body.Point(-.07f, .06f), body.Point(.005f, .11f + .04f * bow), Mint);
        }

        internal void DrawCaptiveMeal(Vector2 position, double elapsed, Color32 shirt)
        {
            float bite = .5f + .5f * Mathf.Sin((float)elapsed * 5);
            var body = new Body(view, position, 1, lean: .07f * bite, height: 1 - .025f * bite);
            body.Draw(shirt, 0, false);
            Dish(view.TryReadDisplayedHand(out var mealHand) ? mealHand : body.Point(.16f,-.04f),true);
            Arm(body.Point(.07f, .06f), Vector2.Lerp(body.Point(.15f, -.015f), body.Point(.10f, .15f), bite), shirt);
        }

        private void DrawWatching(Body body, Color32 shirt, float travel, double elapsed, bool stationary)
        {
            body.Draw(shirt, travel, false);
            if (!stationary) return;
            float look = .5f + .5f * Mathf.Sin((float)elapsed * 2.5f);
            Arm(body.Point(.07f, .06f), body.Point(.13f, .12f + .02f * look), shirt);
        }

        internal void DrawTransformedWorker(Vector2 position, in ConstructionWorkerSnapshot worker, MemberLook form)
        {
            var body = new Body(view, position, worker.NextCell is { } next && next.X < worker.Cell.X ? -1 : 1);
            body.Draw(Teal, worker.NextCell.HasValue ? worker.TravelFraction : 0, false);
            body.DrawAdornments(form);
        }

        internal void DrawPlay(Vector2 position, int facing, ResidentPlayRole role, float step, MemberLook? form)
        {
            var body = new Body(view, position, facing);
            bool chasing = role == ResidentPlayRole.TagChaser;
            bool running = role == ResidentPlayRole.TagRunner;
            bool seller = role is ResidentPlayRole.ShopSellerTakingOrder or ResidentPlayRole.ShopSellerHandingOver;
            var shirt = seller || chasing ? Plum : Teal;
            body.Draw(shirt, step, false);
            if (form.HasValue) body.DrawAdornments(form.Value);
            if (running || chasing)
            {
                float swing = Mathf.Sin(step * 2 * Mathf.PI);
                Arm(body.Point(.075f, .063f), body.Point(chasing ? .20f : .13f, .035f + .068f * swing), shirt);
                return;
            }
            bool exchanging = role is ResidentPlayRole.ShopBuyerReceiving or ResidentPlayRole.ShopSellerHandingOver;
            var hand = body.Point(exchanging ? .19f : .12f, exchanging ? .045f : seller ? -.035f : .13f);
            Arm(body.Point(.075f, .063f), hand, shirt);
            if (seller) Package(hand + Vector2.up * .05f, .153f);
        }

        private void DrawDiningPose(Body body, Color32 shirt, float travel, bool atTable, ShopPhase phase, float progress)
        {
            body.Draw(shirt, travel, false);
            if (atTable && view.TryReadDiningPlace(out var seat,out var dish,out int facing,out _,out _))
            {
                // Food remains on the table. A utensil moves in whole source-pixel steps.
                if(phase==ShopPhase.Eating)
                {
                    float bite=Mathf.Floor((.5f+.5f*Mathf.Sin(progress*Mathf.PI*6))*8)/8;
                    var mouth=view.TryReadDisplayedMouth(out var displayedMouth) ? displayedMouth : seat+new Vector2(facing*.12f,1.25f);
                    var spoon=Vector2.Lerp(dish+Vector2.up*.08f,mouth,bite);
                    spoon=new Vector2(Mathf.Round(spoon.x*64)/64,Mathf.Round(spoon.y*64)/64);
                    view.DrawEatingSpoon(spoon);
                }
                return;
            }
            if (phase == ShopPhase.Eating)
            {
                // The serving belongs to the table once eating starts; the cook owns it while carrying.
                float bite = .5f + .5f * Mathf.Sin(progress * Mathf.PI * 6);
                Arm(body.Point(.07f, .06f), Vector2.Lerp(body.Point(.14f, -.02f), body.Point(.10f, .14f), bite), shirt);
            }
            else if (phase == ShopPhase.AwaitingMeal)
                Arm(body.Point(.06f, .05f), body.Point(.11f, -.065f), shirt);
        }

        private void Dish(Vector2 p,bool carried=false) => view.DrawProp(WorldPropKind.DishFull,p,.154f);

        internal static Vector2 CustomerPosition(in CustomerSnapshot customer, in Fixture f, Vector2? tableCenter, out int facing,
            float walkingOffset = 0)
        {
            if(customer.IsForcedMoving)walkingOffset=0;
            float travel = customer.TravelFraction;
            var cell = customer.Cell;
            var next = customer.NextCell;
            int id = customer.Id;
            var walking = new Vector2(cell.X + .5f + customer.ArrivalOffsetX + (next.X - cell.X) * travel + (id % 5 - 2) * .045f,
                cell.Y + GridActorSymbols.StandingHeight + (next.Y - cell.Y) * travel + customer.TravelLift + walkingOffset);
            float progress = Mathf.Clamp01(customer.Progress);
            var c = walking;
            var phase = customer.Phase;
            bool browsing = phase == ShopPhase.Browsing, picking = phase == ShopPhase.Picking, paying = phase == ShopPhase.Paying;
            if (!customer.IsForcedMoving && customer.ExperienceId == null && f.Valid && (browsing || picking || paying))
            {
                float blend = picking ? 1 : Ease(progress / .28f);
                if (picking || paying) blend *= Ease((1 - progress) / .25f);
                var station = paying ? f.Point(-.29f, -.32f) : f.Point(-.37f, -.35f);
                station.y = f.FloorY + GridActorSymbols.StandingHeight + walkingOffset;
                c = Vector2.Lerp(walking, station, blend);
                if (browsing) c += f.Right * (.048f * Mathf.Sin(progress * Mathf.PI));
            }
            facing = customer.ArrivalOffsetX != 0 ? (customer.ArrivalOffsetX < 0 ? 1 : -1) : next.X < cell.X ? -1 : 1;
            if (!customer.IsForcedMoving && customer.ExperienceId == null && f.Valid && (browsing || picking || paying)) facing = f.Center.x >= c.x ? 1 : -1;
            if (!customer.IsForcedMoving && tableCenter is Vector2 table)
            {
                facing = table.x >= c.x ? 1 : -1;
                c = table + Vector2.ClampMagnitude(c - table, .34f);
            }
            return c;
        }

        internal void DrawCustomer(in CustomerSnapshot customer, in Fixture f, int liftedSlot, bool compact, Vector2? tableCenter,
            bool watching = false, double watchingElapsed = 0)
        {
            var c = CustomerPosition(customer, f, tableCenter, out int facing, view.WalkingOffset(customer));
            bool atDiningPlace = view.TryReadDiningSeat(customer.CharacterId,out var assignedSeat);
            if (atDiningPlace)
            { c=assignedSeat; if(tableCenter.HasValue) facing=tableCenter.Value.x>=c.x?1:-1; }
            bool watchingHere = watching && customer.Cell == customer.NextCell;
            var body = new Body(view, c, facing, lean: watchingHere ? .12f : 0, height: watchingHere ? .97f : 1, insideFurniture: atDiningPlace);
            var appearance = MemberLook.Patron(customer.CharacterId);
            var shirt = appearance.Color;
            if (!compact) body.DrawAdornments(appearance);
            var phase = customer.Phase;
            bool browsing = phase == ShopPhase.Browsing, picking = phase == ShopPhase.Picking, paying = phase == ShopPhase.Paying;
            float progress = Mathf.Clamp01(customer.Progress);
            float travel = customer.Cell == customer.NextCell ? 0 : customer.TravelFraction;
            if (watching)
            {
                DrawWatching(body, shirt, watchingHere ? 0 : travel, watchingElapsed, watchingHere);
                return;
            }
            if (customer.MenuId != null)
            {
                DrawDiningPose(body, shirt, travel, tableCenter.HasValue, phase, progress);
                if (customer.CarryingMeal)
                    Dish(view.TryReadDisplayedHand(out var mealHand) ? mealHand : body.Point(.145f, .04f), true);
                return;
            }
            if (compact)
            {
                body.Draw(shirt, travel, false);
                Basket(view.TryReadDisplayedHand(out var compactHand) ? compactHand : body.Point(-.13f,-.115f),customer.BasketUnits,customer.PurchasedUnits>0);
                return;
            }
            body.Draw(shirt, travel, false);
            bool authored = view.TryReadDisplayedHand(out var displayedHand);
            var basket = authored ? displayedHand : body.Point(-.13f, -.115f);
            Basket(basket, customer.BasketUnits, customer.PurchasedUnits > 0 && customer.BasketUnits == 0);
            var rest = body.Point(.14f, -.038f);
            var handShift = authored ? displayedHand - rest : Vector2.zero;
            var shoulder = body.Point(.09f, .063f) + handShift;
            rest += handShift;
            if (f.Valid && browsing)
            {
                var inspecting = body.Point(.12f, .155f) + handShift;
                Arm(shoulder, Vector2.Lerp(rest, inspecting, Ease(progress / .45f)), shirt);
            }
            else if (f.Valid && picking && liftedSlot >= 0)
            {
                var stock = StockPosition(f, liftedSlot);
                float lower = Mathf.InverseLerp(.25f, .75f, progress);
                var carried = Vector2.Lerp(stock, basket + Vector2.up * .09f, Ease(lower));
                carried.y += .08f * Mathf.Sin(Mathf.PI * lower);
                Arm(shoulder, Vector2.Lerp(rest, carried, Ease(progress / .25f)), shirt);
                Package(carried, .153f);
            }
            else if (f.Valid && paying)
            {
                float reach = Ease(progress / .54f);
                var coin = Vector2.Lerp(rest, f.Point(-.08f, .09f), reach);
                Arm(shoulder, Vector2.Lerp(coin, rest, Ease((progress - .66f) / .34f)), shirt);
                if (progress < .79f)
                {
                    view.DrawProp(WorldPropKind.Coin,coin,.154f);
                }
            }
        }

        private void Basket(Vector2 p, int units, bool purchased) =>
            view.DrawProp(units>0 || purchased ? WorldPropKind.BasketFull : WorldPropKind.BasketEmpty,p,.150f);

        private void Arm(Vector2 shoulder, Vector2 hand, Color32 shirt)
        {
            if (view.UsesCharacterSprites) return;
            // Pixel-art elbows stay square as the hand reaches across and up.
            var elbow = new Vector2(shoulder.x, hand.y);
            Rect((shoulder + elbow) * .5f, .058f, Mathf.Abs(elbow.y - shoulder.y) + .041f, shirt, .148f);
            Rect((elbow + hand) * .5f, Mathf.Abs(hand.x - elbow.x) + .042f, .046f, Skin, .149f);
            Rect(hand, .068f, .061f, Skin, .150f);
        }

        internal readonly struct Body
        {
            private readonly IGridSymbolCanvas view;
            private readonly Vector2 center, horizontal, vertical;
            private readonly float facing, prone;
            private readonly float lean, height;
            private readonly bool insideFixture;
            private readonly Vector2? visibleCorner;
            private readonly Vector2? coveredUpperRight;
            internal Body(IGridSymbolCanvas view, Vector2 center, int facing, Fixture bed = default, float prone = 0,
                float lean = 0, float height = 1, bool insideFurniture = false)
            {
                this.view = view;
                this.center = center + new Vector2(.22f * lean * facing, -.22f * (1 - height));
                this.facing = facing;
                this.prone = prone;
                insideFixture = insideFurniture || bed.Authored && prone > .7f;
                visibleCorner = insideFixture && bed.OccupantClipBelow is float bottom && bed.OccupantClipRight is float edge ? new Vector2(edge, bottom) : null;
                coveredUpperRight = insideFixture ? bed.OccupantCoveredUpperRight : null;
                this.lean = lean; this.height = height;
                horizontal = bed.Valid ? (bed.Authored ? bed.Up : -bed.Up) : Vector2.down;
                vertical = bed.Valid ? bed.Right : Vector2.right;
            }
            internal Vector2 Point(float x, float y)
            {
                var standing = new Vector2((x + y * lean) * facing, y * height);
                return center + (prone == 0 ? standing : Vector2.Lerp(standing, horizontal * x + vertical * y, prone));
            }
            internal void Part(float x, float y, float width, float height, Color32 color, float depth)
            {
                if (view is ICharacterSymbolCanvas { UsesCharacterSprites: true }) return;
                var size = new Vector2(width, height);
                if (prone > 0)
                {
                    var lying = new Vector2(Mathf.Abs(horizontal.x) * width + Mathf.Abs(vertical.x) * height,
                        Mathf.Abs(horizontal.y) * width + Mathf.Abs(vertical.y) * height);
                    size = Vector2.Lerp(size, lying, prone);
                }
                var up = prone == 0 ? new Vector2(lean * facing, this.height) : Vector2.up;
                view.Box(Point(x, y), Vector2.right * (size.x * .5f), up * (size.y * .5f), color, depth);
            }
            internal void DrawAdornments(MemberLook form)
            {
                if (view is ICharacterSymbolCanvas { UsesCharacterSprites: true }) return;
                if (form.Parts == null)
                {
                    DrawPatronCrest(form.Color);
                    return;
                }
                for (int i = 0; i < form.Parts.Count; i++)
                {
                    var part = form.Parts[i];
                    var start = Point(part.Start.x, part.Start.y);
                    var end = Point(part.End.x, part.End.y);
                    var axis = (end - start) * .5f;
                    var across = new Vector2(-axis.y, axis.x).normalized * (part.Width * .5f);
                    view.Box((start + end) * .5f, axis, across, part.Color, .147f);
                }
            }

            private void DrawPatronCrest(Color32 shell)
            {
                const float reach = .52f * .12f;
                for (int side = -1; side <= 1; side += 2)
                {
                    var basePoint = Point(side * .083f, .17f);
                    var tip = Point(side * (.095f + reach), .24f + reach);
                    var axis = (tip - basePoint) * .5f;
                    var across = new Vector2(-axis.y, axis.x).normalized;
                    view.Box((tip + basePoint) * .5f, axis, across * .035f, shell, .146f);
                    view.Box(tip, axis * .18f, across * .018f, Cream, .147f);
                    Part(side * .128f, .02f, .10f, .16f, shell, .144f);
                }
            }

            internal void Draw(Color32 shirt, float step, bool asleep, bool seated = false)
            {
                if (view is ICharacterSymbolCanvas figures && figures.TryDrawCharacter(center, Point(1, 0) - center, Point(0, 1) - center, insideFixture, visibleCorner, coveredUpperRight)) return;
                float stride = Mathf.Sin(step * Mathf.PI * 2);
                if (seated)
                {
                    Part(.03f, -.11f, .18f, .068f, Ink, .140f);
                    Part(.10f, -.16f, .067f, .108f, Ink, .140f);
                }
                else
                {
                    Part(-.052f, -.152f + .028f * stride, .079f, .142f, Ink, .140f);
                    Part(.052f, -.152f - .028f * stride, .079f, .142f, Ink, .140f);
                }
                Part(0, .008f, .214f, .215f, shirt, .141f);
                Part(0, -.074f, .213f, .029f, Cream, .142f);
                Part(-.095f, -.022f, .055f, .103f, Skin, .143f);
                Part(.008f, .180f, .182f, .169f, Skin, .143f);
                Part(-.002f, .255f, .193f, .066f, Hair, .144f);
                Part(-.073f, .200f, .061f, .099f, Hair, .145f);
                Part(.093f, .17f, .043f, .040f, Skin, .144f);
                Part(.052f, .197f, asleep ? .053f : .024f, asleep ? .014f : .028f, Ink, .146f);
            }
        }
    }
}

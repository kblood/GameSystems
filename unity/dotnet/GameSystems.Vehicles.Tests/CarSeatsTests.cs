using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace GameSystems.Vehicles.Tests
{
    /// <summary>CarSeats: the ride seat picked (index.js nearby with ride), the tipped car's way out (escapeAnchors, upward side first)
    /// and the borrowed take's offset.</summary>
    public class CarSeatsTests
    {
        // a four-door car at the origin, facing +Z: driver at -X front, passenger +X front, rear seats behind (car frame = world)
        static List<SeatSpot> Seats(bool rearTaken = false) => new List<SeatSpot>
        {
            new SeatSpot { Id = "driver", Driver = true, Entry = new Vec3(-1.4, 0, -0.25), Usable = true },
            new SeatSpot { Id = "front-passenger", Entry = new Vec3(1.4, 0, -0.25), Usable = true },
            new SeatSpot { Id = "rear-left", Entry = new Vec3(-1.4, 0, -0.72), Usable = true, Taken = rearTaken },
            new SeatSpot { Id = "rear-right", Entry = new Vec3(1.4, 0, -0.72), Usable = true },
        };

        [Test]
        public void ARideNeverTakesTheWheel()
        {
            var seats = Seats();
            // standing at the driver's door: plain F is the driver's seat, Shift+F the seat behind it
            var at = new Vec3(-1.6, 0, -0.2);
            Assert.That(seats[CarSeats.Nearest(seats, at, 2.45, false)].Id, Is.EqualTo("driver"));
            Assert.That(seats[CarSeats.Nearest(seats, at, 2.45, true)].Id, Is.EqualTo("rear-left"));
        }

        [Test]
        public void ARideTakesTheNearestFreeSeatRearIncluded()
        {
            var seats = Seats();
            Assert.That(seats[CarSeats.Nearest(seats, new Vec3(1.6, 0, -0.9), 2.45, true)].Id, Is.EqualTo("rear-right"));
            Assert.That(seats[CarSeats.Nearest(seats, new Vec3(1.6, 0, 0.1), 2.45, true)].Id, Is.EqualTo("front-passenger"));
            // the rear-left seat is taken: from its door the next free one on the far side... is out of reach, so none on this side
            var taken = Seats(rearTaken: true);
            int i = CarSeats.Nearest(taken, new Vec3(-1.6, 0, -0.9), 2.45, true);
            Assert.That(i, Is.EqualTo(-1), "the passenger doors are over 2.45 m away");
            Assert.That(taken[CarSeats.Nearest(taken, new Vec3(-1.6, 0, -0.9), 4, true)].Id, Is.EqualTo("rear-right"));
        }

        [Test]
        public void ByDistanceSortsAndTheHostsSightCheckSkipsBlockedSeats()
        {
            var seats = Seats();
            var order = new List<int>();
            CarSeats.ByDistance(seats, new Vec3(1.6, 0, -0.5), 2.45, true, order);
            Assert.That(order.Select(i => seats[i].Id), Is.EqualTo(new[] { "rear-right", "front-passenger" }));
            // the rear door is blocked (a post): the front one is next
            int pick = CarSeats.Nearest(seats, new Vec3(1.6, 0, -0.5), 2.45, true, i => seats[i].Id != "rear-right");
            Assert.That(seats[pick].Id, Is.EqualTo("front-passenger"));
            // an unusable seat (no anchors) is never offered
            seats[3] = new SeatSpot { Id = "rear-right", Entry = seats[3].Entry, Usable = false };
            CarSeats.ByDistance(seats, new Vec3(1.6, 0, -0.5), 2.45, true, order);
            Assert.That(order.Select(i => seats[i].Id), Is.EqualTo(new[] { "front-passenger" }));
        }

        [Test]
        public void UprightAndTipped()
        {
            Assert.That(CarSeats.Tipped(1), Is.False);
            Assert.That(CarSeats.Tipped(0.8), Is.False);
            Assert.That(CarSeats.Tipped(0.7), Is.True);
            Assert.That(CarSeats.Tipped(-1), Is.True);
        }

        static readonly Vec3 Half = new Vec3(0.9, 0.75, 2.1);

        [Test]
        public void OnItsLeftSideTheWayOutIsTheRightSideAndTheDropIsTowardsTheRoof()
        {
            // rolled 90 degrees onto its left side: its right axis points up, its up axis points to world -X
            Vec3 right = new Vec3(0, 1, 0), up = new Vec3(-1, 0, 0), forward = new Vec3(0, 0, 1);
            var ways = CarSeats.Escapes(new Vec3(0, 0.9, 0), right, up, forward, Half, CarSeats.BoxSides);
            Assert.That(ways[0].Side, Is.EqualTo(1), "the right side faces the sky");
            Assert.That(ways.Select(w => w.Side), Has.No.Member(0), "the left side lies on the ground");
            // dropped beside the roof (world -X), past the car's height (its up half 0.75) and 0.5 m
            Assert.That(ways[0].Landing.X, Is.EqualTo(-(0.75 + CarSeats.LandingOut)).Within(1e-9));
            Assert.That(ways[0].Landing.Z, Is.EqualTo(0).Within(1e-9));
            Assert.That(ways[0].Landing.Y, Is.EqualTo(0.9));
        }

        [Test]
        public void UpsideDownTheSidesAndEndsAreAllWaysOutButNeverThroughTheGround()
        {
            // on its roof: up points down, right flipped
            Vec3 right = new Vec3(-1, 0, 0), up = new Vec3(0, -1, 0), forward = new Vec3(0, 0, 1);
            var ways = CarSeats.Escapes(Vec3.Zero, right, up, forward, Half, CarSeats.BoxSides);
            Assert.That(ways.Count, Is.EqualTo(4));
            Assert.That(ways.Select(w => w.Side), Is.EqualTo(new[] { 0, 1, 2, 3 }), "level sides keep their order");
            // the car's left side faces world +X: the landing is out on +X past the half width
            Assert.That(ways[0].Landing.X, Is.EqualTo(0.9 + CarSeats.LandingOut).Within(1e-9));
        }

        [Test]
        public void LeaningOverTheHigherSideComesFirst()
        {
            // rolled 60 degrees to the left (up.y = 0.5 < 0.75): the right side faces up by sin 60
            double c = System.Math.Cos(System.Math.PI / 3), s = System.Math.Sin(System.Math.PI / 3);
            Vec3 right = new Vec3(c, s, 0), up = new Vec3(-s, c, 0), forward = new Vec3(0, 0, 1);
            Assert.That(CarSeats.Tipped(up.Y), Is.True);
            var ways = CarSeats.Escapes(Vec3.Zero, right, up, forward, Half, CarSeats.BoxSides);
            Assert.That(ways[0].Side, Is.EqualTo(1));
            Assert.That(ways[0].Up, Is.EqualTo(s).Within(1e-12));
            Assert.That(ways.Last().Side, Is.EqualTo(0).Or.EqualTo(2).Or.EqualTo(3));
            Assert.That(ways[0].Landing.X, Is.GreaterThan(0), "the right side still has its own way out to +X");
        }

        [Test]
        public void TheBorrowedTakeMovesFromTheDoorToTheSeat()
        {
            Vec3 door = new Vec3(0, 0, -1.15), seat = new Vec3(0, 0.05, -0.81);
            Assert.That(CarSeats.Shift(door, seat, 0, 2.4, 3.3), Is.EqualTo(door));
            Assert.That(CarSeats.Shift(door, seat, 5, 2.4, 3.3), Is.EqualTo(seat));
            Vec3 mid = CarSeats.Shift(door, seat, 2.85, 2.4, 3.3);
            Assert.That(mid.Z, Is.EqualTo(-0.98).Within(1e-9));
            // an exit runs it backwards: the seat first, then the door
            Assert.That(CarSeats.Shift(door, seat, 0, 2.5, 1.6), Is.EqualTo(seat));
            Assert.That(CarSeats.Shift(door, seat, 4, 2.5, 1.6), Is.EqualTo(door));
        }
    }
}

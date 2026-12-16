using System;

namespace GameSystems.PlayerState
{
    /// <summary>What one hit did: the armour it took, the health it took, and whether it was the killing blow.</summary>
    public readonly struct HitResult
    {
        public readonly double Amount, Absorbed, HealthLost;
        public readonly bool Killed;

        public HitResult(double amount, double absorbed, double healthLost, bool killed)
        {
            Amount = amount; Absorbed = absorbed; HealthLost = healthLost; Killed = killed;
        }
    }

    /// <summary>
    /// The player's health and armour, the OpenCity browser build's numbers (src/game/combat/index.js HEALTH 100, ARMOR 40;
    /// resolve.js damagePlayer): armour takes 65 % of each hit while it lasts, health takes the rest. Plain C#, no engine: the host
    /// feeds hits (shots, crashes, a debug key) and reads the values for its HUD and its death rule.
    /// </summary>
    public sealed class Vitals
    {
        public const double DefaultMaxHealth = 100, DefaultMaxArmour = 40;
        /// <summary>The share of a hit the armour takes while it has any (resolve.js damagePlayer).</summary>
        public const double ArmourShare = 0.65;

        public readonly double MaxHealth, MaxArmour;
        public double Health { get; private set; }
        public double Armour { get; private set; }
        public bool Dead => Health <= 0;
        /// <summary>Hits taken since the last <see cref="Restore"/>, for records and tests.</summary>
        public int Hits { get; private set; }

        /// <summary>After every hit that did something: the hit and its cause ("crash", "debug", ...).</summary>
        public event Action<HitResult, string> Damaged;

        public Vitals(double maxHealth = DefaultMaxHealth, double maxArmour = DefaultMaxArmour, double? armour = null)
        {
            if (!(maxHealth > 0)) throw new ArgumentOutOfRangeException(nameof(maxHealth));
            if (!(maxArmour >= 0)) throw new ArgumentOutOfRangeException(nameof(maxArmour));
            MaxHealth = maxHealth; MaxArmour = maxArmour;
            Health = maxHealth;
            Armour = Clamp(armour ?? maxArmour, 0, maxArmour);
        }

        /// <summary>resolve.js damagePlayer: the armour absorbs min(armour, 65 % of the hit), the health loses the rest (not below 0).</summary>
        public static (double health, double armour) Split(double health, double armour, double damage)
        {
            if (!(damage > 0)) return (health, armour);
            double absorbed = Math.Min(armour, damage * ArmourShare);
            return (Math.Max(0, health - (damage - absorbed)), armour - absorbed);
        }

        /// <summary>A hit of <paramref name="amount"/> points. Nothing happens to the dead or for amounts that are not positive.</summary>
        public HitResult Damage(double amount, string cause = null)
        {
            if (Dead || !(amount > 0)) return default;
            if (double.IsPositiveInfinity(amount)) amount = MaxHealth + MaxArmour / ArmourShare;
            double h0 = Health, a0 = Armour;
            (Health, Armour) = Split(Health, Armour, amount);
            Hits++;
            var hit = new HitResult(amount, a0 - Armour, h0 - Health, Health <= 0);
            Damaged?.Invoke(hit, cause ?? "");
            return hit;
        }

        /// <summary>Adds health up to the maximum; returns what was added. The dead are not healed (see <see cref="Restore"/>).</summary>
        public double Heal(double amount)
        {
            if (Dead || !(amount > 0)) return 0;
            double before = Health;
            Health = Math.Min(MaxHealth, Health + amount);
            return Health - before;
        }

        /// <summary>Adds armour up to the maximum; returns what was added.</summary>
        public double AddArmour(double amount)
        {
            if (Dead || !(amount > 0)) return 0;
            double before = Armour;
            Armour = Math.Min(MaxArmour, Armour + amount);
            return Armour - before;
        }

        /// <summary>Full health and the given armour (the browser's respawn gives back full armour), hits counted from zero.</summary>
        public void Restore(double? armour = null)
        {
            Health = MaxHealth;
            Armour = Clamp(armour ?? MaxArmour, 0, MaxArmour);
            Hits = 0;
        }

        /// <summary>Health as 0..1 of its maximum.</summary>
        public double HealthFraction => Health / MaxHealth;
        /// <summary>Armour as 0..1 of its maximum (0 when the maximum is 0).</summary>
        public double ArmourFraction => MaxArmour > 0 ? Armour / MaxArmour : 0;

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}

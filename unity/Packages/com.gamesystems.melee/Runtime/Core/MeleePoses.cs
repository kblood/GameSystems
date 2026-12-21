using System;

namespace GameSystems.Melee
{
    /// <summary>
    /// The fighting motions as body keys: the browser's extensions/melee/poses.js in this kit's frame, with three changes. A blow is
    /// fully out when the contact window opens (this arena lands it on that step; the browser's keys peaked half way through the
    /// window), the hips turn with the shoulders and the rear heel comes up, and tools have swings of their own instead of a punch
    /// with a tool in it. New beside the browser's: the guard and swings with a bat or a bar, the hold from behind and both its
    /// people, getting up from the back as well as the front. Shared and immutable.
    /// </summary>
    public static class MeleePoses
    {
        const double Sole = PoseChannel.AnkleHeight;

        // the left side leads, the chin is behind the fists, the knees are soft
        static readonly PoseKey Stance = new PoseKey(0, null)
            .Pelvis(0, .885, 0).Hip(.02, .32).Spine(.09, .16).Head(.06)
            .LH(-.15, 1.47, .37).RH(.13, 1.44, .25).LE(-.35, -1, -.10).RE(.35, -1, -.15)
            .LF(-.13, Sole, .19, 0, .10).RF(.16, Sole, -.18, 0, .60).Grip(1, 1).Turn(.15, .15)
            .Tool(0, 1, .2).Two(0, -.11);

        // both hands on the handle, the bat up over the right shoulder
        static readonly PoseKey BatStance = new PoseKey(0, Stance)
            .Hip(.02, .45).Spine(.08, .30).RH(.23, 1.33, .20).LE(-.55, -.75, .1).RE(.75, -.65, -.25)
            .Tool(.22, .90, -.36).Two(1, -.11).Turn(0, 0);

        // a bar in the right hand, the left hand up in front
        static readonly PoseKey BarStance = new PoseKey(0, Stance)
            .Hip(.02, .30).Spine(.08, .14).RH(.27, 1.27, .24).RE(.55, -.85, -.25).LH(-.15, 1.43, .33)
            .Tool(.12, .95, .12).Turn(.15, 0);

        static PoseKey F(double t) => new PoseKey(t, Stance);
        static PoseKey B(double t) => new PoseKey(t, BatStance);
        static PoseKey C(double t) => new PoseKey(t, BarStance);
        static float[] V(double x, double y, double z) => new[] { (float)x, (float)y, (float)z };
        static MeleeClip Still(string name, PoseKey pose) => new MeleeClip(name, StrikeWith.None, 0, null, 0, new PoseKey(0, pose));

        /// <summary>Hands up: the loop between blows, bare handed, with a bat, with a bar.</summary>
        public static readonly MeleeClip Ready = Still("ready", Stance), ReadyBat = Still("ready-bat", BatStance), ReadyBar = Still("ready-bar", BarStance);

        /// <summary>The guard: fists at the brow with the forearms in front; a tool held across.</summary>
        public static readonly MeleeClip Guard = Still("guard", F(0).Pelvis(0, .865, -.02).Spine(.17, .10).Head(.16)
            .LH(-.105, 1.515, .27).RH(.10, 1.50, .235).LE(-.25, -1, .12).RE(.25, -1, .10).Turn(-.35, -.35));
        public static readonly MeleeClip GuardBat = Still("guard-bat", B(0).Pelvis(0, .865, -.02).Hip(.02, .15).Spine(.12, .02).Head(.10)
            .RH(.24, 1.42, .33).RE(.75, -.75, .0).LE(-.65, -.8, .0).Tool(-.95, .30, .10).Two(1, .42));
        public static readonly MeleeClip GuardBar = Still("guard-bar", C(0).Pelvis(0, .865, -.02).Spine(.14, .04).Head(.12)
            .RH(.21, 1.40, .34).RE(.65, -.8, .0).Tool(-.72, .68, .12).LH(-.12, 1.49, .27).LE(-.3, -1, .1).Turn(-.3, 0));

        /// <summary>Someone who will not fight: small, forearms over the face.</summary>
        public static readonly MeleeClip Cover = Still("cover", F(0).Pelvis(0, .80, -.04).Hip(.10, .10).Spine(.30, .02).Head(.24)
            .LH(-.10, 1.45, .27).RH(.11, 1.47, .25).LE(-.35, -1, .15).RE(.35, -1, .15)
            .LF(-.13, Sole, .10, 0, .05).RF(.15, Sole, -.13, 0, .35).Grip(.35, .35).Turn(-.6, -.6));

        /// <summary>Knocked off balance: the guard is open and the knees give. The host leans it along the blow.</summary>
        public static readonly MeleeClip Stagger = Still("stagger", F(0).Pelvis(0, .845, -.03).Hip(-.02, .22).Spine(-.04, .10).Head(.05)
            .LH(-.31, 1.19, .30).RH(.30, 1.16, .24).LE(-.8, -.6, -.3).RE(.8, -.6, -.3)
            .LF(-.17, Sole, .17, 0, 0).RF(.20, Sole, -.20, 0, .5).Grip(.5, .5).Turn(.4, .4));

        // ------------------------------------------------------------ bare hands

        public static readonly MeleeClip Jab = new MeleeClip("jab", StrikeWith.LeftHand, .145, V(.06, 0, 1), .92,
            F(0),
            F(.055).LH(-.19, 1.44, .29).Spine(.08, .08).Pelvis(0, .88, -.01),
            F(.145).LH(-.04, 1.47, .735).LE(-.55, -.75, 0).Turn(1, .1).Pelvis(-.01, .872, .075).Hip(.03, .42).Spine(.13, .34).RH(.115, 1.47, .235),
            F(.195).LH(-.035, 1.465, .725).LE(-.55, -.75, 0).Turn(1, .1).Pelvis(-.01, .872, .075).Hip(.03, .42).Spine(.13, .34).RH(.115, 1.47, .235),
            F(.31).LH(-.13, 1.46, .47).Turn(.4, .15).Pelvis(0, .88, .03).Spine(.10, .22),
            F(.42));

        public static readonly MeleeClip Cross = new MeleeClip("cross", StrikeWith.RightHand, .195, V(-.08, 0, 1), .95,
            F(0),
            F(.085).RH(.19, 1.40, .17).Hip(.02, .46).Spine(.07, .30).Pelvis(.02, .875, -.02),
            F(.195).RH(.02, 1.47, .775).RE(.6, -.7, 0).Turn(-.1, 1).Pelvis(-.03, .865, .115).Hip(.04, -.28).Spine(.15, -.40, .04)
                .LH(-.13, 1.48, .31).RF(.17, .135, -.15, .55, .15),
            F(.250).RH(.01, 1.465, .765).RE(.6, -.7, 0).Turn(-.1, 1).Pelvis(-.03, .865, .115).Hip(.04, -.30).Spine(.15, -.42, .04)
                .LH(-.13, 1.48, .31).RF(.17, .135, -.15, .55, .15),
            F(.385).RH(.10, 1.45, .46).Turn(.1, .4).Pelvis(-.01, .878, .04).Hip(.02, .10).Spine(.10, -.05).RF(.165, .10, -.17, .2, .40),
            F(.52));

        public static readonly MeleeClip Hook = new MeleeClip("hook", StrikeWith.LeftHand, .268, V(.80, .02, .60), .78,
            F(0),
            F(.14).LH(-.40, 1.38, .23).LE(-.95, -.25, -.25).Turn(.4, .1).Hip(.03, .02).Spine(.10, -.22, .05).Pelvis(-.035, .862, .02).RH(.11, 1.48, .235),
            F(.268).LH(-.06, 1.48, .54).LE(-1, -.05, -.10).Turn(.75, .1).Hip(.03, .55).Spine(.09, .42, -.03).Pelvis(.02, .875, .06)
                .LF(-.12, .115, .20, .38, .62).RH(.105, 1.49, .225),
            F(.34).LH(.08, 1.46, .49).LE(-1, -.10, .05).Turn(.75, .1).Hip(.03, .66).Spine(.09, .56, -.03).Pelvis(.025, .875, .06)
                .LF(-.12, .115, .20, .38, .66).RH(.115, 1.49, .22),
            F(.47).LH(-.06, 1.43, .42).LE(-.75, -.6, -.05).Turn(.4, .1).Hip(.02, .45).Spine(.09, .28).LF(-.13, .095, .19, .12, .30),
            F(.64));

        /// <summary>A front kick with the rear leg, the ball of the foot into the belly.</summary>
        public static readonly MeleeClip Kick = new MeleeClip("kick", StrikeWith.RightFoot, .335, V(0, .12, 1), 1.10,
            F(0),
            F(.10).Pelvis(-.055, .882, .015).Hip(.0, .15).Spine(.08, .12).RF(.15, .19, -.10, .75, .30).LF(-.13, Sole, .19, 0, -.05),
            F(.215).Pelvis(-.085, .895, .03).Hip(-.10, -.05).Spine(.10, .06).RF(.08, .52, .33, .25, .05).LF(-.13, Sole, .19, 0, -.30)
                .LH(-.17, 1.43, .33).RH(.17, 1.38, .24),
            F(.335).Pelvis(-.075, .888, .105).Hip(-.30, -.16, .03).Spine(.12, -.02).RF(.02, .90, .885, -.30, 0).LF(-.13, Sole, .19, 0, -.45)
                .LH(-.20, 1.38, .30).RH(.23, 1.24, .12).RE(.6, -.7, -.4),
            F(.40).Pelvis(-.075, .888, .105).Hip(-.30, -.16, .03).Spine(.12, -.02).RF(.02, .89, .87, -.28, 0).LF(-.13, Sole, .19, 0, -.45)
                .LH(-.20, 1.38, .30).RH(.23, 1.24, .12).RE(.6, -.7, -.4),
            F(.52).Pelvis(-.075, .892, .05).Hip(-.12, -.05).Spine(.10, .04).RF(.08, .52, .36, .20, .05).LF(-.13, Sole, .19, 0, -.30)
                .LH(-.17, 1.43, .33).RH(.17, 1.38, .22),
            F(.68).Pelvis(-.03, .882, .01).Hip(0, .20).Spine(.09, .12).RF(.15, .15, -.08, .25, .40).LF(-.13, Sole, .19, 0, -.05),
            F(.81));

        /// <summary>The butt of the gun in the right hand, down across the side of the head.</summary>
        public static readonly MeleeClip Whip = new MeleeClip("whip", StrikeWith.GunButt, .25, V(-.62, -.35, .70), .82,
            F(0).RH(.19, 1.32, .28),
            F(.13).RH(.35, 1.58, .08).RE(.9, -.35, -.25).Hip(.02, .45).Spine(.03, .32, -.04).Pelvis(.02, .885, -.02).LH(-.17, 1.42, .32).Turn(.1, .2),
            F(.25).RH(.08, 1.52, .55).RE(.85, -.45, -.05).Hip(.04, -.15).Spine(.13, -.32, .05).Pelvis(-.02, .87, .09)
                .RF(.17, .125, -.15, .45, .25).LH(-.16, 1.40, .26).Turn(.1, .3),
            F(.32).RH(-.08, 1.34, .49).RE(.85, -.5, .05).Hip(.04, -.25).Spine(.17, -.44, .05).Pelvis(-.02, .866, .09)
                .RF(.17, .125, -.15, .45, .25).LH(-.18, 1.36, .24).Turn(.1, .3),
            F(.45).RH(.06, 1.30, .38).RE(.6, -.8, -.1).Hip(.02, .10).Spine(.11, -.05).Pelvis(0, .88, .03).RF(.165, .095, -.17, .15, .45),
            F(.59).RH(.19, 1.32, .28));

        /// <summary>Down on the rear knee beside someone on the ground, one blow to the body, and up again.</summary>
        public static readonly MeleeClip GroundTakedown = new MeleeClip("takedown", StrikeWith.RightHand, .36, V(-.05, -.75, .65), 1.11,
            F(0),
            F(.18).Pelvis(.02, .69, .07).Hip(.22, .30).Spine(.18, .26).Head(.15).LF(-.16, Sole, .31, 0, .05).RF(.17, .115, -.27, .55, .30)
                .RH(.33, 1.14, .16).RE(.7, .1, -.8).LH(-.24, 1.02, .36),
            F(.36).Pelvis(0, .52, .16).Hip(.45, -.10).Spine(.42, -.30).Head(.05).LF(-.16, Sole, .33, 0, 0).RF(.17, .135, -.31, .95, .15)
                .RH(.04, .47, .80).RE(.6, .4, -.5).Turn(.3, .5).LH(-.27, .72, .42),
            F(.45).Pelvis(0, .515, .16).Hip(.45, -.12).Spine(.42, -.32).Head(.05).LF(-.16, Sole, .33, 0, 0).RF(.17, .135, -.31, .95, .15)
                .RH(.04, .48, .79).RE(.6, .4, -.5).Turn(.3, .5).LH(-.27, .72, .42),
            F(.68).Pelvis(.01, .72, .07).Hip(.20, .15).Spine(.22, .02).Head(.10).LF(-.15, Sole, .27, 0, .05).RF(.165, .105, -.24, .40, .40)
                .RH(.16, 1.10, .40).LH(-.20, 1.16, .38),
            F(.94));

        /// <summary>The right arm round the neck from behind, the left hand locking it, then lowering them.</summary>
        public static readonly MeleeClip Hold = new MeleeClip("subdue", StrikeWith.RightHand, 1.0, V(-1, 0, .1), .33,
            F(0),
            F(.16).RH(.30, 1.44, .34).RE(.9, -.35, .05).LH(-.27, 1.40, .30).Grip(.2, .2).Hip(.02, .10).Spine(.08, .02).Turn(0, 0),
            F(.34).RH(-.13, 1.47, .43).RE(.75, -.35, .65).LH(-.24, 1.45, .30).LE(-.8, -.6, .1).Grip(.45, .6).Turn(0, -.2)
                .Pelvis(.02, .87, .03).Hip(.02, .10).Spine(.02, -.10).Head(-.02, .30).LF(-.17, Sole, .20, 0, -.05).RF(.18, Sole, -.17, 0, .5),
            F(.80).RH(-.17, 1.46, .37).RE(.75, -.45, .60).LH(-.17, 1.45, .30).LE(-.8, -.6, .1).Grip(.8, .8).Turn(0, -.2)
                .Pelvis(.02, .85, -.04).Hip(-.04, .10).Spine(-.05, -.08).Head(-.02, .32).LF(-.17, Sole, .20, 0, -.05).RF(.18, Sole, -.17, 0, .5),
            F(1.0).RH(-.17, 1.38, .37).RE(.75, -.45, .60).LH(-.17, 1.37, .30).LE(-.8, -.6, .1).Grip(.8, .8).Turn(0, -.2)
                .Pelvis(.02, .78, -.05).Hip(.05, .10).Spine(.05, -.08).Head(.05, .30).LF(-.17, Sole, .20, 0, -.05).RF(.18, .10, -.20, .3, .5),
            F(1.22).RH(.18, 1.05, .38).RE(.8, -.6, 0).LH(-.22, 1.05, .36).LE(-.8, -.6, 0).Grip(.2, .2).Turn(.4, .4)
                .Pelvis(.01, .74, 0).Hip(.20, .15).Spine(.22, .02).Head(.10, .05).LF(-.16, Sole, .20, 0, 0).RF(.18, .105, -.20, .35, .5),
            F(1.6));

        /// <summary>Whom the hold is on, from the moment it starts: hands to the arm, then the knees give.</summary>
        public static readonly MeleeClip Held = new MeleeClip("held", StrikeWith.None, 1.0, null, .33,
            F(0).Pelvis(0, .91, 0).Hip(0, 0).Spine(.02, 0).LH(-.25, .92, .08).RH(.25, .92, .08).LE(-.4, -.2, -1).RE(.4, -.2, -1)
                .Grip(.2, .2).Turn(0, 0).LF(-.10, Sole, .02, 0, -.08).RF(.10, Sole, -.02, 0, .08).Head(0),
            F(.32).Pelvis(0, .90, -.02).Hip(-.05, 0).Spine(-.08, 0).LH(-.24, 1.22, .27).RH(.24, 1.22, .27).LE(-.7, -.7, 0).RE(.7, -.7, 0)
                .Grip(.3, .3).Turn(-.4, -.4).LF(-.11, Sole, .06, 0, -.10).RF(.11, Sole, -.04, 0, .10).Head(-.10),
            F(.55).Pelvis(0, .88, -.05).Hip(-.08, 0).Spine(-.12, .05).LH(-.08, 1.40, .20).RH(.10, 1.39, .20).LE(-.8, -.7, .1).RE(.8, -.7, .1)
                .Grip(.75, .75).Turn(-.7, -.7).LF(-.12, Sole, .12, 0, -.12).RF(.12, Sole, -.02, 0, .12).Head(-.12, .1),
            F(.82).Pelvis(0, .84, -.06).Hip(-.06, 0).Spine(-.08, -.05).LH(-.08, 1.36, .20).RH(.10, 1.35, .20).LE(-.8, -.7, .1).RE(.8, -.7, .1)
                .Grip(.6, .6).Turn(-.7, -.7).LF(-.12, Sole, .12, 0, -.12).RF(.12, Sole, -.02, 0, .12).Head(0, -.05),
            F(1.0).Pelvis(0, .74, -.06).Hip(0, 0).Spine(.10, 0).LH(-.22, 1.02, .24).RH(.22, 1.0, .24).LE(-.7, -.7, -.2).RE(.7, -.7, -.2)
                .Grip(.25, .25).Turn(0, 0).LF(-.12, Sole, .12, 0, -.12).RF(.12, Sole, -.02, 0, .12).Head(.30, 0));

        // ------------------------------------------------------------ a sidestep: written to the right, the host mirrors the lean

        public static readonly MeleeClip Dodge = new MeleeClip("dodge", StrikeWith.None, .035, null, 0,
            F(0),
            F(.09).Pelvis(.05, .80, 0).Spine(.20, .12, -.17).Head(.08).LH(-.11, 1.41, .30).RH(.12, 1.39, .25),
            F(.20).Pelvis(.03, .79, 0).Spine(.22, .12, -.13).Head(.08).LH(-.11, 1.40, .30).RH(.12, 1.38, .25),
            F(.39));

        // ------------------------------------------------------------ a tool in the hands

        /// <summary>Two hands: across from the right.</summary>
        public static readonly MeleeClip BatSwing = new MeleeClip("swing-bat", StrikeWith.Tool, .24, V(-.92, -.05, .38), 1.18,
            B(0),
            B(.11).RH(.31, 1.36, .05).Tool(.38, .62, -.68).Hip(.02, .60).Spine(.06, .52).Pelvis(.03, .878, -.03),
            B(.24).RH(.05, 1.27, .50).Tool(.10, .06, 1).Hip(.03, -.22).Spine(.11, -.22).Pelvis(-.03, .862, .10).RF(.17, .13, -.15, .5, .15).LE(-.8, -.6, .1).RE(.6, -.8, 0),
            B(.31).RH(-.14, 1.25, .43).Tool(-.86, .02, .50).Hip(.03, -.40).Spine(.10, -.50).Pelvis(-.03, .862, .10).RF(.17, .135, -.15, .55, .05).LE(-.8, -.6, -.2).RE(.5, -.85, .1),
            B(.42).RH(-.26, 1.31, .25).Tool(-.72, .52, -.46).Hip(.02, -.36).Spine(.09, -.55).Pelvis(-.02, .87, .07).RF(.17, .12, -.16, .4, .15).LE(-.8, -.6, -.3).RE(.4, -.9, .1),
            B(.62));

        /// <summary>Two hands: back across from the left.</summary>
        public static readonly MeleeClip BatBack = new MeleeClip("back-bat", StrikeWith.Tool, .22, V(.92, -.05, .38), 1.18,
            B(0).RH(-.20, 1.30, .30).Tool(-.75, .50, -.42).Hip(.02, -.25).Spine(.09, -.42).LE(-.8, -.6, -.3).RE(.4, -.9, .1),
            B(.09).RH(-.24, 1.28, .22).Tool(-.70, .40, -.60).Hip(.02, -.36).Spine(.08, -.55).Pelvis(-.03, .872, 0).LE(-.8, -.6, -.3).RE(.4, -.9, .1),
            B(.22).RH(-.02, 1.28, .50).Tool(-.10, .06, 1).Hip(.03, .28).Spine(.10, .06).Pelvis(.0, .866, .08).LE(-.6, -.8, 0).RE(.7, -.7, 0),
            B(.29).RH(.17, 1.27, .43).Tool(.86, .08, .50).Hip(.03, .48).Spine(.08, .34).Pelvis(.01, .87, .07).LE(-.5, -.85, .1).RE(.8, -.6, -.2),
            B(.40).RH(.29, 1.32, .20).Tool(.62, .58, -.52).Hip(.02, .52).Spine(.08, .42).Pelvis(.01, .878, .02),
            B(.60));

        /// <summary>Two hands: down from over the head, onto the shoulder.</summary>
        public static readonly MeleeClip BatOver = new MeleeClip("over-bat", StrikeWith.Tool, .32, V(-.10, -.86, .50), 1.14,
            B(0),
            B(.17).RH(.10, 1.70, .06).Tool(.05, .45, -.90).Hip(-.06, .25).Spine(-.08, .16).Pelvis(.01, .905, -.03).LE(-.8, -.3, .4).RE(.8, -.3, .4),
            B(.32).RH(.03, 1.40, .48).Tool(-.02, .02, 1).Hip(.08, -.02).Spine(.24, -.06).Pelvis(-.01, .85, .10).RF(.17, .125, -.15, .45, .30).LE(-.7, -.7, 0).RE(.7, -.7, 0),
            B(.40).RH(.0, 1.12, .47).Tool(-.05, -.42, .92).Hip(.12, -.08).Spine(.34, -.12).Pelvis(-.01, .835, .10).RF(.17, .125, -.15, .45, .30).LE(-.7, -.7, 0).RE(.7, -.7, 0),
            B(.56).RH(.12, 1.18, .38).Tool(.12, .35, .90).Hip(.05, .20).Spine(.16, .10).Pelvis(0, .87, .04).RF(.165, .10, -.17, .2, .45),
            B(.80));

        /// <summary>One hand: the same three with a bar.</summary>
        public static readonly MeleeClip BarSwing = new MeleeClip("swing-bar", StrikeWith.Tool, .24, V(-.86, -.20, .46), 1.10,
            C(0),
            C(.11).RH(.37, 1.44, .06).RE(.9, -.35, -.35).Tool(.30, .80, -.52).Hip(.02, .48).Spine(.04, .34).Pelvis(.02, .882, -.02),
            C(.24).RH(.05, 1.38, .57).RE(.75, -.65, 0).Tool(-.05, .20, .98).Hip(.03, -.22).Spine(.12, -.36).Pelvis(-.03, .866, .10).RF(.17, .13, -.15, .5, .15).LH(-.19, 1.38, .30),
            C(.31).RH(-.15, 1.28, .48).RE(.7, -.7, .15).Tool(-.86, .02, .50).Hip(.03, -.34).Spine(.13, -.52).Pelvis(-.03, .866, .10).RF(.17, .13, -.15, .5, .10).LH(-.26, 1.34, .24),
            C(.42).RH(-.17, 1.24, .36).RE(.6, -.8, .15).Tool(-.70, .55, .30).Hip(.02, -.22).Spine(.11, -.40).Pelvis(-.02, .872, .07).RF(.17, .115, -.16, .35, .20).LH(-.27, 1.36, .24),
            C(.62));

        public static readonly MeleeClip BarBack = new MeleeClip("back-bar", StrikeWith.Tool, .22, V(.86, -.10, .50), 1.10,
            C(0).RH(-.12, 1.25, .38).RE(.6, -.8, .15).Tool(-.70, .55, .20).Hip(.02, -.12).Spine(.10, -.32).LH(-.27, 1.36, .24),
            C(.09).RH(-.17, 1.34, .29).RE(.7, -.7, .3).Tool(-.75, .55, -.30).Hip(.02, -.25).Spine(.08, -.45).Pelvis(-.02, .875, .01).LH(-.29, 1.34, .22),
            C(.22).RH(.06, 1.38, .57).RE(.8, -.6, 0).Tool(.02, .16, .98).Hip(.03, .20).Spine(.10, .0).Pelvis(0, .868, .08).LH(-.21, 1.38, .24),
            C(.29).RH(.27, 1.33, .47).RE(.85, -.5, -.2).Tool(.84, .12, .50).Hip(.03, .36).Spine(.08, .20).Pelvis(.01, .872, .07).LH(-.18, 1.40, .28),
            C(.40).RH(.36, 1.31, .28).RE(.75, -.6, -.3).Tool(.62, .74, .08).Hip(.02, .36).Spine(.08, .22).Pelvis(.01, .878, .03),
            C(.60));

        public static readonly MeleeClip BarOver = new MeleeClip("over-bar", StrikeWith.Tool, .32, V(-.12, -.86, .50), 1.08,
            C(0),
            C(.17).RH(.24, 1.72, .04).RE(.8, .1, .3).Tool(.05, .62, -.78).Hip(-.04, .38).Spine(-.05, .26).Pelvis(.01, .90, -.03).LH(-.18, 1.40, .32),
            C(.32).RH(.07, 1.48, .55).RE(.75, -.65, 0).Tool(-.05, .06, 1).Hip(.08, -.14).Spine(.22, -.26).Pelvis(-.02, .855, .10).RF(.17, .125, -.15, .45, .25).LH(-.24, 1.30, .28),
            C(.40).RH(.02, 1.14, .52).RE(.7, -.7, 0).Tool(-.08, -.45, .90).Hip(.12, -.20).Spine(.30, -.34).Pelvis(-.02, .84, .10).RF(.17, .125, -.15, .45, .25).LH(-.28, 1.20, .24),
            C(.56).RH(.14, 1.14, .42).RE(.6, -.8, -.1).Tool(.05, .55, .80).Hip(.05, .12).Spine(.16, -.04).Pelvis(0, .87, .04).RF(.165, .10, -.17, .2, .45).LH(-.18, 1.36, .28),
            C(.80));

        // ------------------------------------------------------------ getting up, 0..1 of the reaction's progress

        /// <summary>Off the front: hands under, one knee, up. The host blends in from the body as it lies.</summary>
        public static readonly MeleeClip RecoverFront = new MeleeClip("recover-front", StrikeWith.None, 0, null, 0,
            F(0).Pelvis(0, .36, -.16).Hip(1.05, 0).Spine(.18, 0).Head(-.45).LH(-.24, .09, .42).RH(.24, .09, .42).LE(-.8, .2, -.6).RE(.8, .2, -.6)
                .LF(-.14, .13, -.62, 1.0, 0).RF(.15, .13, -.60, 1.0, .1).Grip(.05, .05).Turn(1, 1),
            F(.34).Pelvis(0, .45, -.10).Hip(.98, 0).Spine(.30, 0).Head(-.35).LH(-.22, .09, .36).RH(.22, .09, .36).LE(-.8, .1, -.6).RE(.8, .1, -.6)
                .LF(-.14, .16, -.30, .5, 0).RF(.16, .13, -.50, 1.0, .15).Grip(.05, .05).Turn(1, 1),
            F(.60).Pelvis(0, .56, .0).Hip(.42, .05).Spine(.36, .05).Head(-.10).LH(-.17, .62, .36).RH(.20, .50, .30).LE(-.8, -.3, -.4).RE(.8, -.3, -.4)
                .LF(-.14, Sole, .24, 0, 0).RF(.16, .13, -.34, .95, .25).Grip(.2, .1).Turn(1, 1),
            F(.82).Pelvis(0, .76, .02).Hip(.18, .20).Spine(.24, .10).Head(.02).LH(-.19, 1.10, .38).RH(.19, 1.02, .32)
                .LF(-.13, Sole, .22, 0, .05).RF(.16, .10, -.23, .35, .45).Grip(.5, .5).Turn(.5, .5),
            F(1));

        /// <summary>Off the back: sit up on one hand, a foot under, up.</summary>
        public static readonly MeleeClip RecoverBack = new MeleeClip("recover-back", StrikeWith.None, 0, null, 0,
            F(0).Pelvis(0, .15, -.12).Hip(-.65, 0).Spine(.35, 0).Head(.25).LH(-.26, .30, .10).RH(.30, .09, -.32).LE(-.8, .1, -.6).RE(.7, .2, -.7)
                .LF(-.13, .09, .42, -.1, -.1).RF(.14, .09, .34, -.05, .2).Grip(.1, .05).Turn(.6, 1),
            F(.34).Pelvis(.04, .18, -.08).Hip(-.30, .12, -.10).Spine(.45, .10, -.25).Head(.10).LH(-.20, .60, .32).RH(.32, .09, -.17).LE(-.8, -.2, -.5).RE(.8, .1, -.6)
                .LF(-.13, Sole, .30, 0, -.05).RF(.15, .09, .20, .1, .3).Grip(.2, .05).Turn(.5, 1),
            F(.60).Pelvis(.01, .52, .02).Hip(.38, .15).Spine(.36, .05).Head(-.05).LH(-.18, .72, .42).RH(.27, .52, .18).LE(-.8, -.4, -.3).RE(.8, -.3, -.4)
                .LF(-.13, Sole, .24, 0, 0).RF(.16, .12, -.14, .55, .35).Grip(.3, .2).Turn(.5, .8),
            F(.82).Pelvis(0, .76, .02).Hip(.18, .22).Spine(.24, .10).Head(.02).LH(-.18, 1.12, .38).RH(.19, 1.04, .30)
                .LF(-.13, Sole, .20, 0, .08).RF(.16, .095, -.18, .2, .5).Grip(.5, .5).Turn(.4, .4),
            F(1));

        /// <summary>The clip a move plays with what is in the hands; null for a move this library has none for.</summary>
        public static MeleeClip Of(MeleeMove move, MoveSet moves)
        {
            if (move == null) return null;
            bool two = TwoHanded(moves);
            switch (move.Id)
            {
                case "jab": return Jab;
                case "cross": return Cross;
                case "hook": return Hook;
                case "kick": return Kick;
                case "whip": return Whip;
                case "takedown": return GroundTakedown;
                case "subdue": return Hold;
                case "dodge": return Dodge;
                case "swing": return two ? BatSwing : BarSwing;
                case "back": return two ? BatBack : BarBack;
                case "over": return two ? BatOver : BarOver;
                default: return null;
            }
        }

        public static MeleeClip ReadyOf(MoveSet moves) => moves?.Weapon == null ? Ready : TwoHanded(moves) ? ReadyBat : ReadyBar;
        public static MeleeClip GuardOf(MoveSet moves) => moves?.Weapon == null ? Guard : TwoHanded(moves) ? GuardBat : GuardBar;
        static bool TwoHanded(MoveSet moves) => moves?.Weapon != null && moves.AnimClass == "bat";

        /// <summary>Every clip (tests, a pose sheet).</summary>
        public static readonly System.Collections.Generic.IReadOnlyList<MeleeClip> All = new[]
        {
            Ready, ReadyBat, ReadyBar, Guard, GuardBat, GuardBar, Cover, Stagger, Jab, Cross, Hook, Kick, Whip, GroundTakedown, Hold, Held, Dodge,
            BatSwing, BatBack, BatOver, BarSwing, BarBack, BarOver, RecoverFront, RecoverBack,
        };
    }
}

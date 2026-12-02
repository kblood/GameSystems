import { attitude, clamp, makeRig } from '../lib/rig.mjs';

export const scenarios = [
  { id: 'tolvan', async run({ backend }) {
    const truck = { id: 'truck', model: 'tolvan_box' };
    const rig = await makeRig(backend, { gravity: false, ground: false, cars: [
      { ...truck, terrainMask: 0, motion: { linear: [0, 0, 12.5] } },
      { id: 'car', model: 'aster_sedan', terrainMask: 0, position: [0, 0, 9] },
    ] });
    let metrics;
    try {
      rig.run(1);
      const heavy = rig.car('truck').state();
      const light = rig.car().state();
      metrics = {
        'truck.impact.carDeltaV': light.linear[2],
        'truck.impact.truckDeltaV': 12.5 - heavy.linear[2],
        'truck.impact.carDamage': 1 - light.health,
        'truck.impact.truckDamage': 1 - heavy.health,
      };
    } finally {
      rig.dispose();
    }

    let tipSpeed = 25;
    for (let speed = 14; speed <= 24; speed++) {
      const turn = await makeRig(backend, { cars: [{
        ...truck, motion: { linear: [0, 0, speed] },
        prepare(vehicle, id) {
          vehicle.setPart(id, 'tailgate', 1);
          vehicle.step(3);
          if (!vehicle.storeCargo(id, { id: 'pallets', sizeM: [2, 1.6, 4.8], massKg: 1500 }).ok) {
            throw new Error('Could not load the Tolvan rollover fixture');
          }
          vehicle.setPart(id, 'tailgate', 0);
          vehicle.step(3);
        },
      }] });
      try {
        const car = turn.car('truck');
        if (turn.run(4, (_, time) => {
          const state = car.state();
          const error = speed - state.speed;
          car.controls({ throttle: clamp(error * 0.5, 0, 1), brake: clamp(-error * 0.3, 0, 1), steer: time > 0.5 ? 1 : 0 });
          return attitude(state.quaternion).up < 0.5;
        })) {
          tipSpeed = speed;
          break;
        }
      } finally {
        turn.dispose();
      }
    }
    metrics['truck.rollover.tipSpeedMps'] = tipSpeed;
    return { metrics, bounds: {
      'truck.impact.carDeltaV': [7, 16],
      'truck.impact.truckDeltaV': [0.5, 5],
      'truck.impact.carDamage': [0.08, 1],
      'truck.impact.truckDamage': [0, 0.01],
      'truck.rollover.tipSpeedMps': [15, 22],
    } };
  } },
];

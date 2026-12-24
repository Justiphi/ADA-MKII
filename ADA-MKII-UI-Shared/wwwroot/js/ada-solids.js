// Turns the parts of a design into solids, holes and all. Built on Manifold,
// whose results are always watertight. It is WebAssembly, so what it makes is
// not garbage collected: whoever asks for a solid must delete() it.

import start from '../lib/modelling/manifold.bundle.js';

const ROUND_SEGMENTS = 64;

let kit;

/** Loads the library. Everything else here needs this to have finished. */
export async function ready() {
  kit ??= start().then(loaded => {
    loaded.setup();
    return loaded;
  });
  kit = await kit;
}

/** One solid for each copy of a part, in place, with the holes cut. */
export function solidsOf(part, holes) {
  return scrap(keep => {
    const shape = keep(shapeOf(part, keep));
    const cutters = holes.flatMap(hole => {
      const cutter = keep(shapeOf(hole, keep));
      return hole.placements.map(m => keep(cutter.transform(m)));
    });

    return part.placements.map(m => {
      const placed = shape.transform(m);
      if (cutters.length === 0) {
        return placed;
      }
      return kit.Manifold.difference([keep(placed), ...cutters]);
    });
  });
}

/** Everything fused into one, so that a printer is not told to fill the same space twice. */
export function fused(solids) {
  return kit.Manifold.union(solids);
}

/** A solid's surface as loose triangles: nine numbers each, facing outwards. */
export function trianglesOf(solid) {
  const { numProp, vertProperties, triVerts } = solid.getMesh();
  const loose = new Float32Array(triVerts.length * 3);

  triVerts.forEach((vertex, i) => {
    for (let axis = 0; axis < 3; axis++) {
      loose[i * 3 + axis] = vertProperties[vertex * numProp + axis];
    }
  });
  return loose;
}

/** A part about its own centre. */
function shapeOf(part, keep) {
  const { Manifold } = kit;

  switch (part.shape) {
    case 'box':
      return part.round ? roundedBox(part, keep) : Manifold.cube([part.width, part.depth, part.height], true);

    case 'sphere':
      return keep(Manifold.sphere(0.5, ROUND_SEGMENTS)).scale([part.width, part.depth, part.height]);

    case 'cylinder':
      return cone(part, part.diameter, part.diameter, part.height, keep);

    case 'cone':
      return cone(part, part.diameter, part.topDiameter, part.height, keep);

    case 'tube': {
      const outside = keep(cone(part, part.diameter, part.diameter, part.height, keep));
      const inside = keep(cone(part, part.innerDiameter, part.innerDiameter, part.height * 1.1, keep));
      return outside.subtract(inside);
    }

    case 'ring': {
      const wire = keep(kit.CrossSection.circle(part.thickness / 2, ROUND_SEGMENTS / 2));
      return keep(wire.translate([(part.diameter - part.thickness) / 2, 0])).revolve(ROUND_SEGMENTS);
    }

    case 'gear': {
      const wheel = raised(gearOutline(part), part.height, keep);
      if (!part.innerDiameter) {
        return wheel;
      }
      const bore = keep(cone({}, part.innerDiameter, part.innerDiameter, part.height * 1.1, keep));
      return keep(wheel).subtract(bore);
    }

    case 'revolve':
      return outline(part.points, keep).revolve(ROUND_SEGMENTS);

    default:
      return raised(part.points, part.height, keep);
  }
}

/** Also cylinders. Flat sides are measured across, as a spanner would. */
function cone({ sides }, bottom, top, height, keep) {
  if (!sides) {
    return kit.Manifold.cylinder(height, bottom / 2, top / 2, ROUND_SEGMENTS, true);
  }

  const widen = 0.5 / Math.cos(Math.PI / sides);
  // A corner starts out on the x axis. PartGeometry expects a flat facing -y.
  return keep(kit.Manifold.cylinder(height, bottom * widen, top * widen, sides, true)).rotate([0, 0, 180 / sides - 90]);
}

function roundedBox({ width, depth, height, round }, keep) {
  const ball = keep(kit.Manifold.sphere(round, 24));
  const corners = [];

  for (const x of [-1, 1]) {
    for (const y of [-1, 1]) {
      for (const z of [-1, 1]) {
        corners.push(keep(ball.translate([x * (width / 2 - round), y * (depth / 2 - round), z * (height / 2 - round)])));
      }
    }
  }
  return kit.Manifold.hull(corners);
}

function raised(points, height, keep) {
  return outline(points, keep).extrude(height, 0, 0, 1, true);
}

/** Only outlines given anticlockwise count as solid, so each is taken both ways round. */
function outline(points, keep) {
  const { CrossSection } = kit;
  return keep(CrossSection.union([points, [...points].reverse()].map(way => keep(new CrossSection([way])))));
}

function gearOutline({ diameter, teeth }) {
  const outer = diameter / 2;
  const root = outer - 2.25 * diameter / (teeth + 2);
  const pitch = 2 * Math.PI / teeth;
  const points = [];

  for (let i = 0; i < teeth; i++) {
    for (const [at, radius] of [[-0.27, root], [-0.12, outer], [0.12, outer], [0.27, root]]) {
      const angle = (i + at) * pitch;
      points.push([Math.cos(angle) * radius, Math.sin(angle) * radius]);
    }
  }
  return points;
}

/** Runs something that makes solids along the way, and frees those it keep()s. */
function scrap(make) {
  const used = [];
  try {
    return make(solid => {
      used.push(solid);
      return solid;
    });
  } finally {
    used.forEach(solid => solid.delete());
  }
}

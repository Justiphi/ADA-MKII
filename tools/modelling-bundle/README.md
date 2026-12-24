# The 3D libraries

Everything in `ADA-MKII-UI-Shared/wwwroot/lib/modelling/` is generated from this
directory and committed, so building ADA needs no Node:

- [three.js](https://github.com/mrdoob/three.js) (MIT) draws.
- [Manifold](https://github.com/elalish/manifold) (Apache 2.0) builds the solids
  and cuts the holes. Its results are always watertight, which is what 3D
  printing needs and what cutting plain triangles does not give.

They are bundled rather than fetched from a CDN because the phone app has to
work with no network beyond the ADA server.

To update one, or to use something else from three.js, edit `package.json` or
`three.js`, then:

```bash
npm install
npm run build
```

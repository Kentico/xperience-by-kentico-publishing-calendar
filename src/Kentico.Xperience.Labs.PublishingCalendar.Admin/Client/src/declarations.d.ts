// Stylesheets are bundled by webpack (style-loader, css-loader). TypeScript 6 checks
// side-effect imports (noUncheckedSideEffectImports), so it needs a declaration for them.
declare module "*.css";

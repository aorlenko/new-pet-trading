import { Link, Route, Routes } from "react-router";
import { featureRoutes, workspaceContributions } from "./featureRegistry";
import "./header.css";

function Workspace() {
  if (workspaceContributions.length === 0) {
    return <p>No workspace features are registered.</p>;
  }

  return workspaceContributions.map(({ id, Component }) => <Component key={id} />);
}

export function App() {
  return (
    <>
      <header className="app-header">
        <div className="platform-title">
          <h1>PetTrading Platform</h1>
          <span className="beta-badge">Beta</span>
        </div>
        {featureRoutes.length > 0 && (
          <nav aria-label="Features">
            <ul>
              <li><Link to="/">Workspace</Link></li>
              {featureRoutes.map(({ path, label }) => (
                <li key={path}><Link to={path}>{label}</Link></li>
              ))}
            </ul>
          </nav>
        )}
      </header>
      <main>
        <Routes>
          <Route path="/" element={<Workspace />} />
          {featureRoutes.map(({ path, Component }) => (
            <Route key={path} path={path} element={<Component />} />
          ))}
          <Route path="*" element={<p>Page not found. <Link to="/">Back to workspace</Link></p>} />
        </Routes>
      </main>
    </>
  );
}

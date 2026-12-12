import "./globals.css";

export const metadata = {
  title: "ApplyMate AI | Personal Job Search Copilot",
  description:
    "Local-first AI-powered job discovery, tailored resume studio, application pipeline, and interview preparation workspace."
};

export default function RootLayout({ children }) {
  return (
    <html lang="en">
      <body>{children}</body>
    </html>
  );
}

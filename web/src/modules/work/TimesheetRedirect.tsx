import { Navigate, useParams } from 'react-router-dom';

/** Workflow/notification links point at /timesheets/:id — the sheet lives inside the work-management page. */
export default function TimesheetRedirect() {
  const { id } = useParams();
  return <Navigate to={`/work-management?view=timesheet&sheet=${encodeURIComponent(id ?? '')}`} replace />;
}

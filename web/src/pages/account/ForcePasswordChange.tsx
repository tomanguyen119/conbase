import { LogOut } from 'lucide-react';
import { Alert, Button, Card, CardBody } from '../../design-system';
import { useAuth } from '../../stores/authStore';
import { ChangePasswordForm } from './MePage';

/** Shown instead of the app when the administrator requires a password change (first login / reset). */
export default function ForcePasswordChange() {
  const { me, logout } = useAuth();
  return (
    <div className="flex min-h-screen items-center justify-center bg-canvas p-4">
      <Card className="w-full max-w-lg">
        <CardBody>
          <h1 className="text-xl font-semibold">Đổi mật khẩu bắt buộc</h1>
          <p className="mt-1 text-sm text-ink-muted">Xin chào {me?.fullName}. Quản trị viên yêu cầu bạn đặt mật khẩu mới trước khi tiếp tục.</p>
          <Alert tone="info" className="my-4">Sau khi đổi, bạn sẽ đăng nhập lại bằng mật khẩu mới.</Alert>
          <ChangePasswordForm />
          <Button variant="ghost" className="mt-4" icon={<LogOut className="h-4 w-4" />} onClick={() => logout()}>Đăng xuất</Button>
        </CardBody>
      </Card>
    </div>
  );
}

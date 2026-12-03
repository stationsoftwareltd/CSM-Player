Imports Microsoft.VisualBasic.ApplicationServices

Namespace My
    Partial Friend Class MyApplication

        ' /nvrclock and /nvrsetclock run without a window: read (or set) the NVR's clock, print it and exit
        Private Sub MyApplication_Startup(sender As Object, e As StartupEventArgs) Handles Me.Startup
            If NvrClock.IsRequested(e.CommandLine) Then
                Environment.ExitCode = NvrClock.Run(e.CommandLine)
                e.Cancel = True
            End If
        End Sub

    End Class
End Namespace

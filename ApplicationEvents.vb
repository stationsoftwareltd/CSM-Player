Imports Microsoft.VisualBasic.ApplicationServices

Namespace My
    Partial Friend Class MyApplication

        ' /nvrclock, /nvrsetclock and /snapshot run without a window for CSM's Net2 Monitor:
        ' do the job, print the result and exit
        Private Sub MyApplication_Startup(sender As Object, e As StartupEventArgs) Handles Me.Startup
            If NvrClock.IsRequested(e.CommandLine) Then
                Environment.ExitCode = NvrClock.Run(e.CommandLine)
                e.Cancel = True
            ElseIf NvrSnapshot.IsRequested(e.CommandLine) Then
                Environment.ExitCode = NvrSnapshot.Run(e.CommandLine)
                e.Cancel = True
            End If
        End Sub

    End Class
End Namespace
